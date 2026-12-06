using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Codex.Core;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Models;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace Codex.Tests;

public class ContentSystemTests : IDisposable
{
    private readonly string _tempPath;

    public ContentSystemTests()
    {
        _tempPath = Path.Combine(Path.GetTempPath(), "CodexTests_" + Guid.NewGuid());
        Directory.CreateDirectory(_tempPath);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempPath))
        {
            Directory.Delete(_tempPath, true);
        }
    }

    [Fact]
    public void ContentRegistry_Should_RegisterAndRetrieveAbilities()
    {
        var registry = new ContentRegistry();
        var ability = new AbilityDefinition { Id = "fireball", SystemId = "dnd5e", PackId = "srd", Name = "Fireball" };

        registry.RegisterAbility(ability, 0);
        var retrieved = registry.GetAbility("dnd5e:fireball");

        Assert.NotNull(retrieved);
        Assert.Equal("Fireball", retrieved.Name);
    }

    [Fact]
    public void ContentRegistry_Should_RegisterAndRetrieveActors()
    {
        var registry = new ContentRegistry();
        var actor = new ActorDefinition { Id = "bob", SystemId = "dnd5e", PackId = "test", Name = "Bob the Blacksmith" };

        registry.RegisterActor(actor, 0);
        var retrieved = registry.GetActor("dnd5e:bob");

        Assert.NotNull(retrieved);
        Assert.Equal("Bob the Blacksmith", retrieved.Name);
    }

    [Fact]
    public async Task YamlLoader_Should_LoadFullPack()
    {
        // 1. Setup Manifest
        var manifestJson = @"{
            ""id"": ""test-pack"",
            ""systemId"": ""dnd5e"",
            ""name"": ""Test Pack"",
            ""version"": ""1.0.0""
        }";
        File.WriteAllText(Path.Combine(_tempPath, "manifest.json"), manifestJson);

        Directory.CreateDirectory(Path.Combine(_tempPath, "abilities"));
        Directory.CreateDirectory(Path.Combine(_tempPath, "actors"));
        Directory.CreateDirectory(Path.Combine(_tempPath, "locations"));

        File.WriteAllText(Path.Combine(_tempPath, "abilities", "fireball.yaml"), "id: fireball\nname: Fireball");
        File.WriteAllText(Path.Combine(_tempPath, "actors", "bob.yaml"), "id: bob\nname: Bob");
        File.WriteAllText(Path.Combine(_tempPath, "locations", "inn.yaml"), "id: inn\nname: The Rusty Tankard");

        // 2. Load
        var registry = new ContentRegistry();
        var loader = new YamlContentPackLoader(registry);
        await loader.LoadPackAsync(_tempPath);

        // 3. Verify
        Assert.NotNull(registry.GetAbility("dnd5e:fireball"));
        Assert.NotNull(registry.GetActor("dnd5e:bob"));
        Assert.NotNull(registry.GetLocation("dnd5e:inn"));
    }

    [Fact]
    public async Task YamlLoader_Loads_An_Ability_With_A_Script_Effect_And_Says_The_Script_Is_Ignored()
    {
        File.WriteAllText(Path.Combine(_tempPath, "manifest.json"), @"{ ""id"": ""old-pack"", ""systemId"": ""dnd5e"" }");
        Directory.CreateDirectory(Path.Combine(_tempPath, "abilities"));
        File.WriteAllText(Path.Combine(_tempPath, "abilities", "burn.yaml"),
            "id: burn\nname: Burn\neffects:\n  - type: Damage\n    params:\n      Script: \"world.Log(\\\"x\\\")\"\n");
        File.WriteAllText(Path.Combine(_tempPath, "abilities", "plain.yaml"),
            "id: plain\nname: Plain\neffects:\n  - type: Damage\n    params:\n      amount: 3\n");

        var registry = new ContentRegistry();
        var loader = new YamlContentPackLoader(registry);
        await loader.LoadPackAsync(_tempPath);

        Assert.NotNull(registry.GetAbility("dnd5e:burn"));
        Assert.NotNull(registry.GetAbility("dnd5e:plain"));
        var problem = Assert.Single(loader.TakeProblems());
        Assert.Contains("burn", problem);
        Assert.Contains("old-pack", problem);
        Assert.Contains("ignored", problem);
    }

    [Fact]
    public async Task YamlLoader_Should_HandleActorInheritance()
    {
        // 1. Setup Manifest
        var manifestJson = @"{
            ""id"": ""test-pack"",
            ""systemId"": ""dnd5e""
        }";
        File.WriteAllText(Path.Combine(_tempPath, "manifest.json"), manifestJson);
        Directory.CreateDirectory(Path.Combine(_tempPath, "actors"));

        // 2. Setup Base Actor in Registry
        var registry = new ContentRegistry();
        var baseActor = new ActorDefinition
        {
            Id = "humanoid",
            SystemId = "dnd5e",
            PackId = "core",
            Name = "Base Humanoid",
            Tags = new List<string> { "Humanoid" },
            Properties = new Dictionary<string, object> { { "Speed", 30 } }
        };
        registry.RegisterActor(baseActor, 0);

        // 3. Setup YAML for derived actor
        var banditYaml = @"
id: bandit
name: Bandit
inherits: dnd5e:humanoid
tags:
  - Hostile
properties:
  ArmorClass: 12
";
        File.WriteAllText(Path.Combine(_tempPath, "actors", "bandit.yaml"), banditYaml);

        // 4. Load
        var loader = new YamlContentPackLoader(registry);
        await loader.LoadPackAsync(_tempPath);

        // 5. Verify
        var bandit = registry.GetActor("dnd5e:bandit");
        Assert.NotNull(bandit);
        Assert.Equal("Bandit", bandit.Name);
        Assert.Contains("Humanoid", bandit.Tags); // Inherited
        Assert.Contains("Hostile", bandit.Tags); // Added
        Assert.Equal(30, Convert.ToInt32(bandit.Properties["Speed"])); // Inherited
        Assert.Equal(12, Convert.ToInt32(bandit.Properties["ArmorClass"])); // Added
    }

    [Fact]
    public async Task ExportedZipPack_RoundTripsThroughLoader()
    {
        // B5: ContentPackExporter writes zip entries as "abilities/fireball.yaml" (no leading
        // slash). The loader used to match on ".Contains(\"/abilities/\")", which never matched
        // what the exporter actually produced, so nothing exported by the Authoring app ever
        // loaded back in. Prove the round trip works end to end.
        var manifest = new PackManifest("test-pack", "Test Pack", "1.0.0", "dnd5e");
        var ability = new AbilityDefinition { Id = "fireball", Name = "Fireball" };
        var entry = new ContentEntry { Id = "alert", Type = "feat", Name = "Alert", Tags = { "origin" }, Properties = { ["category"] = "origin" } };

        var zipPath = Path.Combine(_tempPath, "test-pack.zip");
        var exporter = new ContentPackExporter();
        await exporter.ExportToZipAsync(manifest, new[] { ability }, Array.Empty<ActorDefinition>(), Array.Empty<LocationDefinition>(), zipPath, new[] { entry });

        var registry = new ContentRegistry();
        var loader = new YamlContentPackLoader(registry);
        await loader.LoadPackAsync(zipPath);

        var loaded = registry.GetAbility("dnd5e:fireball");
        Assert.NotNull(loaded);
        Assert.Equal("Fireball", loaded.Name);

        var feat = registry.GetEntry("dnd5e", "feat", "alert");
        Assert.NotNull(feat);
        Assert.Equal("origin", feat!.Properties["category"]);
        Assert.Equal("test-pack", feat.PackId);
        Assert.Contains("test-pack", registry.GetPacks().Select(p => p.Id));
    }
}