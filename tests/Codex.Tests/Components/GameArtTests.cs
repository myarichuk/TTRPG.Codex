using Bunit;
using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Runtime;
using Codex.Web.Components.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace Codex.Tests.Components;

/// <summary>The pictures of classes, creatures, peoples and items, and who gets one in place of initials.</summary>
public class GameArtTests : ComponentTestBase
{
    private static readonly string Folder = Path.Combine(TestPaths.RepoRoot, "src", "Codex.Web", "wwwroot", "lib", "game-icons");

    /// <summary>The licence asks for the author of each symbol, so one that is added without a credit fails here.</summary>
    [Fact]
    public void EveryPicture_HasItsFileAndItsAuthor()
    {
        var credits = File.ReadAllText(Path.Combine(Folder, "LICENSE.txt")).Split([',', '\n'], StringSplitOptions.TrimEntries).ToHashSet();
        var icons = GameArt.Icons.ToList();
        Assert.True(icons.Count > 80);
        Assert.Empty(icons.Where(i => !File.Exists(Path.Combine(Folder, i + ".svg"))));
        Assert.Empty(icons.Where(i => !credits.Contains(i)));
        Assert.Empty(Directory.EnumerateFiles(Folder, "*.svg").Select(f => Path.GetFileNameWithoutExtension(f)).Except(icons));
    }

    [Theory]
    [InlineData("equipment", "longsword", "Martial Melee Weapons", "broadsword")]
    [InlineData("equipment", "longbow", "Martial Ranged Weapons", "bow-arrow")]
    [InlineData("equipment", "light-crossbow", "Simple Ranged Weapons", "crossbow")]
    [InlineData("equipment", "string", "Adventuring Gear", "knapsack")]
    [InlineData("equipment", "burglars-pack", "Equipment Packs", "backpack")]
    [InlineData("equipment", "cartographer-tools", "Artisan's Tools", "anvil")]
    [InlineData("equipment", "block-and-tackle", "Adventuring Gear", "rope-coil")]
    [InlineData("magic-item", "ring-of-protection", "Rings", "ring")]
    [InlineData("equipment", "flute", "Musical Instruments", "flute")]
    [InlineData("equipment", "lute", "Musical Instruments", "lyre")]
    [InlineData("equipment", "iron-spikes", "Adventuring Gear", "knapsack")]
    [InlineData("equipment", "rowboat", "Vehicles", "sailboat")]
    [InlineData("equipment", "quarterstaff", "Simple Melee Weapons", "bo")]
    [InlineData("magic-item", "wand-of-lightning-bolts", "Wands", "crystal-wand")]
    [InlineData("magic-item", "staff-of-fire", "Staffs", "wizard-staff")]
    [InlineData("magic-item", "hammer-of-thunderbolts", "Weapons", "warhammer")]
    [InlineData("magic-item", "arrow-of-slaying", "Weapons", "arrow-flights")]
    [InlineData("ancestry", "cliffborn", null, "hooded-figure")]
    [InlineData("magic-item", "flame-tongue", "Weapons", "crossed-swords")]
    [InlineData("class", "wizard", null, "spell-book")]
    [InlineData("class", "wizard-class", null, "spell-book")]
    [InlineData("class", "blood-hunter", null, "swords-emblem")]
    [InlineData("ancestry", "leshy-ancestry", null, "tree-face")]
    public void AnEntry_IsDrawnByItsIdThenItsCategory(string type, string id, string? category, string icon)
    {
        var entry = new ContentEntry { Id = id, Type = type };
        if (category != null) entry.Properties["category"] = category;
        Assert.Equal(icon, GameArt.For(entry)?.Icon);
    }

    [Fact]
    public void ACreature_IsDrawnByItsTypeOrItsTraits_AndARuleNotAtAll()
    {
        Assert.Equal("wolf-head", GameArt.ForCreature(new Dictionary<string, object> { ["creatureType"] = "Swarm of Tiny Beasts" })?.Icon);
        Assert.Equal("shambling-zombie", GameArt.ForCreature(new Dictionary<string, object> { ["traits"] = new List<object> { "medium", "humanoid", "undead" } })?.Icon);
        Assert.Null(GameArt.ForCreature(new Dictionary<string, object>()));
        Assert.Null(GameArt.For(new ContentEntry { Id = "cover", Type = "rule" }));
    }

    /// <summary>A campaign's own creature may share its id with one in a book: it wears its own type.</summary>
    [Fact]
    public void AHomebrewEntry_IsNotDrawnAsTheBooksOfTheSameId()
    {
        ContentEntry Goblin(string pack, string type) => new() { Id = "goblin", SystemId = "s", Type = "monster", PackId = pack, Name = "Goblin", Properties = { ["creatureType"] = type } };
        var registry = NSubstitute.Substitute.For<IContentRegistry>();
        NSubstitute.SubstituteExtensions.Returns(registry.GetEntry("s", "monster", "goblin"), Goblin("book", "humanoid"));
        Services.AddSingleton(registry);
        string? Of(ContentEntry entry) => Render<Emblem>(p => p.Add(e => e.Entry, entry)).Find(".emblem").GetAttribute("data-emblem");

        Assert.Equal("daemon-skull", Of(Goblin("", "fiend")));
        Assert.Equal("hooded-figure", Of(Goblin("book", "דמוי אדם"))); // shown in Hebrew
    }

    private static string? Shown(IRenderedComponent<ActorAvatar> avatar) => avatar.Find(".avatar").GetAttribute("data-emblem");

    [Fact]
    public void AnAvatar_ShowsTheClass_TheCreature_OrInitials()
    {
        string? Of(ActorDocument actor) => Shown(Render<ActorAvatar>(p => p.Add(a => a.Actor, actor)));

        Assert.Equal("spell-book", Of(new() { Name = "Veyra", Kind = ActorKind.PlayerCharacter, Sheet = { ["class"] = "wizard" } }));
        Assert.Equal("shambling-zombie", Of(new() { Name = "Drowned Sailor", Kind = ActorKind.Monster, Sheet = { ["creatureType"] = "undead" } }));
        // A revealed person does not tell whose numbers they have, and a stranger reaches a player with nothing on the sheet.
        Assert.Null(Of(new() { Name = "Lord Varr", Kind = ActorKind.NonPlayerCharacter, Visibility = ActorVisibility.Known, Sheet = { ["creatureType"] = "undead" } }));
        Assert.Null(Of(ActorRepository.Mask(new() { Id = "a1", Name = "Ghoul", Kind = ActorKind.Monster, Visibility = ActorVisibility.Unknown, BlueprintId = "s:ghoul", Sheet = { ["creatureType"] = "undead", ["class"] = "wizard" } })));
    }
}
