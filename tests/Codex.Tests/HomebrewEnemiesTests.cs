using Codex.Core.AI;
using Codex.Core.WorldBuilder;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Systems;
using Codex.Runtime;
using Codex.Web.Services;

namespace Codex.Tests;

/// <summary>Kinds of enemies ("Constable", "Motorbike gang member") as homebrew in every system: one that declares no creature type gets a plain one,
/// and the world builder is told to write them.</summary>
public class HomebrewEnemiesTests
{
    private static readonly CampaignAccess Dm = new("c1", "dm", CampaignRole.DM);

    private static SystemDefinition Shipped(string id) => SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", id, "system.yaml"));

    private const string Neon = """
        id: neon
        name: Neon
        attributes:
          - { key: nerve, label: Nerve, min: 1, max: 8 }
        resources:
          - { key: Wounds, label: Wounds, maxKey: Wounds_Max, isPrimary: true }
        entityTypes:
          - { type: chrome, label: Chrome, folder: chrome }
        """;

    [Fact]
    public void ASystemWithNoCreatureType_GetsAPlainOne_InItsOwnTerms()
    {
        var system = SystemDefinitionLoader.Parse(Neon);

        var type = Assert.Single(system.EntityTypes, t => t.ActorBlueprint);
        Assert.Equal(("creature", false), (type.Type, type.PlayerFacing));
        Assert.Equal(new[] { "threat", "wants", "moves", "weakness", "hitPoints", "nerve" }, type.Fields.Select(f => f.Key));
        Assert.Equal("Wounds", type.Fields.Single(f => f.Key == "hitPoints").Label);

        // Its entries start a sheet as any stat block does.
        var actor = YamlContentPackLoader.ToActorBlueprint(new ContentEntry { Id = "ganger", Type = "creature", SystemId = "neon", Name = "Motorbike gang member", Properties = { ["hitPoints"] = 6L, ["nerve"] = 5L } }, type, system.PrimaryResource);
        Assert.Equal((6, 5L), (actor.Resources["Wounds"], actor.Properties["nerve"]));
    }

    [Fact]
    public void ThePlainType_NeverTakesAKeyTheSystemUses_NorJoinsATypeOfItsOwn()
    {
        var taken = SystemDefinitionLoader.Parse(Neon + "\n  - { type: creature, label: Pet, folder: pets }\n");
        Assert.Equal("foe", Assert.Single(taken.EntityTypes, t => t.ActorBlueprint).Type);

        var own = SystemDefinitionLoader.Parse(Neon + "\n  - { type: goon, label: Goon, folder: goons, actorBlueprint: true }\n");
        Assert.Equal("goon", Assert.Single(own.EntityTypes, t => t.ActorBlueprint).Type);
    }

    [Fact]
    public void ThePlainType_IsWordedInTheSystemsLanguages()
    {
        var folder = Directory.CreateTempSubdirectory("codex-neon-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "system.yaml"), Neon);
            File.WriteAllText(Path.Combine(folder, "system.ru.yaml"), "attributes:\n  nerve: { label: Выдержка }\n");
            var system = SystemDefinitionLoader.Load(Path.Combine(folder, "system.yaml"));

            var russian = system.Localize("ru").FindType("creature")!;
            Assert.Equal(("Существо", "Чего хочет", "Выдержка"), (russian.Label, russian.Fields[1].Label, russian.Fields.Single(f => f.Key == "nerve").Label));
            Assert.Equal("Creature", system.Localize("he").FindType("creature")!.Label); // the system has no Hebrew, so nothing in it is
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public async Task TheChat_IsToldTheGamesEnemies_AndWhichHomebrewTypeTheyAre()
    {
        var saving = WorldBuilderTests.ServiceFor(Shipped("fitd-srd"), new ContentRegistry());
        var prompt = AiPrompts.WorldChat(await saving.Service.ChatRequestAsync(new CampaignDocument { Id = "c1", SystemId = "fitd-srd", Name = "Saltmarrow" }, Dm));

        Assert.Contains("homebrew entries of type \"foe\" with \"bestiary\": true", prompt);
        Assert.Contains("a city watch captain", prompt);
        Assert.Contains("foe (Foe, a foe)", prompt);
        Assert.Contains("or the ref of a homebrew foe in the same proposal", prompt);
    }

    [Theory]
    [InlineData("e1")]
    [InlineData("constable")]
    [InlineData("[[Constable]]")]
    public async Task APersonWhoseStatsNameAnEnemyOfTheSameProposal_StartsFromIt(string stats)
    {
        var system = Shipped("fitd-srd");
        var saving = WorldBuilderTests.ServiceFor(system, new ContentRegistry());
        var campaign = new CampaignDocument { Id = "c1", SystemId = "fitd-srd" };
        var bundle = new WorldBundle();
        bundle.Drafts.Add(new WorldDraft { Ref = "p1", Kind = DraftKinds.Npc, Name = "Harl Venn", Pitch = "On the take.", Cast = true, SuggestedStats = stats });
        bundle.Drafts.Add(new WorldDraft { Ref = "e1", Kind = DraftKinds.Homebrew, Type = "foe", Name = "Constable", Pitch = "A tired lawman.", Bestiary = true, Properties = { ["tier"] = 2L, ["clockSize"] = 6L } });
        Assert.Same(bundle.Drafts[1], WorldBuilderService.ProposedCreature(bundle, bundle.Drafts[0], system));

        await saving.Service.SaveAsync(campaign, Dm, bundle);

        Assert.Equal("Constable", Assert.Single(saving.Stored.Bestiary).Name);
        var venn = Assert.Single(saving.Actors);
        Assert.Equal(("Harl Venn", 2L, 6L, "foe"), (venn.Name, Convert.ToInt64(venn.Sheet["tier"]), Convert.ToInt64(venn.Sheet["clockSize"]), venn.Sheet["kind"]));
    }
}
