using System.IO.Compression;
using Codex.Plugin.Abstractions;
using Codex.Rules;

namespace Codex.Tests;

/// <summary>
/// The order files come in from a folder is the disk's, and from an archive its maker's, so what a pack loads as may not depend on it. An entry inheriting
/// from one read later lost its base on one machine and not on another, and an id used twice was won by whichever file came first. The archives here put
/// their files in a chosen order, which a test cannot do to a disk; both are read by the same rule.
/// </summary>
public sealed class ContentPackFileOrderTests : IDisposable
{
    private readonly string _scratch = Directory.CreateTempSubdirectory("codex-pack-order-").FullName;
    private int _packs;

    public void Dispose() => Directory.Delete(_scratch, recursive: true);

    private static readonly SystemDefinition System = new()
    {
        Id = "t",
        Name = "T",
        EntityTypes =
        {
            new ContentTypeDefinition { Type = "charm", Label = "Charm", Folder = "charms" },
            new ContentTypeDefinition { Type = "rite", Label = "Rite", Folder = "rites" }
        }
    };

    private static string Manifest(string id, int priority) => $"id: {id}\nname: {id}\nversion: 1.0.0\nsystemId: t\npriority: {priority}\n";

    private string Zip(IEnumerable<(string Name, string Text)> files, string id = "p", int priority = 0)
    {
        var path = Path.Combine(_scratch, $"{++_packs}.zip");
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (name, text) in files.Prepend(("manifest.yaml", Manifest(id, priority))))
        {
            using var writer = new StreamWriter(archive.CreateEntry(name).Open());
            writer.Write(text);
        }

        return path;
    }

    private string Folder(IEnumerable<(string Name, string Text)> files, string id = "p", int priority = 0)
    {
        var root = Path.Combine(_scratch, $"{++_packs}");
        foreach (var (name, text) in files.Prepend(("manifest.yaml", Manifest(id, priority))))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(root, name))!);
            File.WriteAllText(Path.Combine(root, name), text);
        }

        return root;
    }

    private static async Task<(ContentRegistry Registry, IReadOnlyList<string> Problems)> Load(params string[] packs)
    {
        var registry = new ContentRegistry();
        var loader = new YamlContentPackLoader(registry);
        foreach (var pack in packs) await loader.LoadPackAsync(pack, System);
        return (registry, loader.TakeProblems());
    }

    /// <summary>The same files first to last, last to first, and as a folder.</summary>
    private async Task EachWay((string Name, string Text)[] files, Action<ContentRegistry, IReadOnlyList<string>> check)
    {
        foreach (var pack in new[] { Zip(files), Zip(files.Reverse()), Folder(files), Folder(files.Reverse()) })
        {
            var (registry, problems) = await Load(pack);
            check(registry, problems);
        }
    }

    [Fact]
    public Task AnEntry_InheritsFromOneInALaterFile_AndThroughAnother() => EachWay(new[]
    {
        ("charms/a.yaml", "- { id: small, inherits: middle, properties: { size: 1 } }\n- { id: same-file, inherits: after }\n- { id: after, name: After }\n"),
        ("charms/m.yaml", "- { id: middle, inherits: 'rite:base', properties: { colour: red } }\n"),
        ("rites/z.yaml", "- { id: base, name: Base, properties: { size: 9, weight: 3 } }\n")
    }, (registry, problems) =>
    {
        Assert.Empty(problems);
        var small = registry.GetEntry("t", "charm", "small")!;
        Assert.Equal("Base", small.Name);
        Assert.Equal((1L, "red", 3L), (small.Properties["size"], small.Properties["colour"], small.Properties["weight"]));
        Assert.Equal("After", registry.GetEntry("t", "charm", "same-file")!.Name);
    });

    [Fact]
    public Task AnAbilityAndAnActor_InheritFromOneInALaterFile() => EachWay(new[]
    {
        ("abilities/a.yaml", "- { id: bolt, inherits: 't:spark' }\n"),
        ("abilities/b.yaml", "- { id: spark, name: Spark }\n"),
        ("actors/a.yaml", "- { id: chief, inherits: 't:raider' }\n"),
        ("actors/b.yaml", "- { id: raider, name: Raider }\n")
    }, (registry, problems) =>
    {
        Assert.Empty(problems);
        Assert.Equal("Spark", registry.GetAbility("t:bolt")!.Name);
        Assert.Equal("Raider", registry.GetActor("t:chief")!.Name);
    });

    [Fact]
    public Task AnIdUsedTwice_IsTheFirstFilesByName() => EachWay(new[]
    {
        ("charms/a.yaml", "- { id: twice, name: First }\n"),
        ("charms/b/a.yaml", "- { id: twice, name: Second }\n"),
        ("charms/c.yaml", "- { id: twice, name: Third }\n")
    }, (registry, _) => Assert.Equal("First", registry.GetEntry("t", "charm", "twice")!.Name));

    [Fact]
    public Task Flavor_ReachesAnEntryOfTheSamePack_WhateverComesFirst() => EachWay(new[]
    {
        ("charms/a.yaml", "- { id: a, name: A }\n"),
        ("flavor/charms/a.yaml", "- { id: a, flavor: Old. }\n"),
        ("flavor/charms/b.yaml", "- { id: a, flavor: New. }\n")
    }, (registry, _) => Assert.Equal("New.", registry.GetEntry("t", "charm", "a")!.Properties["flavor"]));

    [Fact]
    public Task TheTypesAPackBrings_AreInTheOrderOfTheirNames() => EachWay(new[]
    {
        ("rites/a.yaml", "- { id: a, name: A }\n"),
        ("charms/a.yaml", "- { id: a, name: A }\n"),
        ("bells/a.yaml", "- { id: a, name: A }\n")
    }, (registry, _) => Assert.Equal(new[] { "bells", "charm", "rite" }, registry.GetEntryTypes("t")));

    [Fact]
    public Task ABaseThatIsNotThere_IsStillAProblem_AndTheEntryLoads() => EachWay(new[]
    {
        ("charms/a.yaml", "- { id: a, name: A, inherits: nothing }\n"),
        ("charms/b.yaml", "- { id: b, name: B }\n")
    }, (registry, problems) =>
    {
        Assert.Contains("inherits from nothing, which was not found", Assert.Single(problems));
        Assert.NotNull(registry.GetEntry("t", "charm", "a"));
    });

    /// <summary>Entries that inherit from each other have no base to start from: one of them is told so, always the same one, and all of them load.</summary>
    [Fact]
    public Task EntriesThatInheritFromEachOther_AllLoad_WithAProblem() => EachWay(new[]
    {
        ("charms/a.yaml", "- { id: a, inherits: b, properties: { a: 1 } }\n"),
        ("charms/b.yaml", "- { id: b, inherits: c, properties: { b: 1 } }\n"),
        ("charms/c.yaml", "- { id: c, inherits: a, properties: { c: 1 } }\n")
    }, (registry, problems) =>
    {
        Assert.Contains("Entry charm/c in pack p inherits from a", Assert.Single(problems));
        Assert.Equal(3, registry.GetEntry("t", "charm", "a")!.Properties.Count);
        Assert.NotNull(registry.GetEntry("t", "charm", "c"));
    });

    /// <summary>A chain is as long as whoever made the pack likes, so it is not followed by recursion.</summary>
    [Fact]
    public async Task AVeryLongChain_IsFollowedToItsEnd()
    {
        const int length = 50_000;
        var chain = string.Concat(Enumerable.Range(0, length).Select(i => $"- {{ id: e{i}, inherits: e{i + 1} }}\n"));

        var (registry, problems) = await Load(Zip(new[] { ("charms/a.yaml", chain), ("charms/b.yaml", $"- {{ id: e{length}, name: Last }}\n") }));

        Assert.Empty(problems);
        Assert.Equal("Last", registry.GetEntry("t", "charm", "e0")!.Name);
    }

    /// <summary>An entry that replaces another pack's and says so by inheriting from its own id takes that pack's as its base, not itself.</summary>
    [Fact]
    public async Task AnEntryThatReplacesAnotherPacks_InheritsFromTheOneItReplaces()
    {
        var core = Zip(new[] { ("charms/a.yaml", "- { id: a, name: A, properties: { size: 9 } }\n") }, "core");
        var house = Zip(new[] { ("charms/a.yaml", "- { id: a, inherits: a, properties: { colour: red } }\n") }, "house", priority: 5);

        var (registry, problems) = await Load(core, house);

        Assert.Empty(problems);
        var entry = registry.GetEntry("t", "charm", "a")!;
        Assert.Equal(("house", "A", 9L, "red"), (entry.PackId, entry.Name, entry.Properties["size"], entry.Properties["colour"]));
    }
}
