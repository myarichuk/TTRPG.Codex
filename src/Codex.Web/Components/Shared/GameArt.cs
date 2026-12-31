using Codex.Plugin.Abstractions;

namespace Codex.Web.Components.Shared;

/// <summary>A picture for something in the game: a symbol from <c>wwwroot/lib/game-icons</c> on its own colour. A class wears it on a shield.</summary>
public sealed record GameArt(string Icon, string Colour, bool Shield = false)
{
    public string Url => $"/lib/game-icons/{Icon}.svg";

    private const string Things = "#3a2c1d";

    private static readonly Dictionary<string, GameArt> Classes = new()
    {
        ["barbarian"] = new("battle-axe", "#8f2a1c", true),
        ["bard"] = new("lyre", "#9a3f73", true),
        ["cleric"] = new("heraldic-sun", "#94691b", true),
        ["druid"] = new("deer-head", "#5d7431", true),
        ["fighter"] = new("crossed-swords", "#76503a", true),
        ["lorekeeper"] = new("open-book", "#5a5488", true),
        ["mechanist"] = new("gear-hammer", "#80602a", true),
        ["monk"] = new("fist", "#2b7479", true),
        ["paladin"] = new("griffin-shield", "#4b6d9c", true),
        ["ranger"] = new("pocket-bow", "#36633f", true),
        ["rogue"] = new("cloak-dagger", "#46454f", true),
        ["sorcerer"] = new("dragon-head", "#a84d19", true),
        ["theurge"] = new("book-aura", "#7a4a96", true),
        ["vanguard"] = new("roman-shield", "#3c5a73", true),
        ["warden"] = new("oak-leaf", "#4a6a3c", true),
        ["warlock"] = new("curled-tentacle", "#5b3480", true),
        ["witch"] = new("cauldron", "#3f5b4a", true),
        ["wizard"] = new("spell-book", "#2c478f", true),
    };

    /// <summary>A class with no symbol of its own, someone's homebrew.</summary>
    private static readonly GameArt AnyClass = new("swords-emblem", "#5e4a36", true);

    private static readonly Dictionary<string, GameArt> Peoples = new()
    {
        ["beastkin"] = new("wolf-head", "#6b5130"),
        ["dragonborn"] = new("dragon-head", "#8a3b22"),
        ["dwarf"] = new("dwarf-face", "#7a4a2a"),
        ["elf"] = new("woman-elf-face", "#3f6a4e"),
        ["gnome"] = new("bad-gnome", "#8a5a2a"),
        ["goblin"] = new("goblin-head", "#5d7431"),
        ["goliath"] = new("giant", "#5a6470"),
        ["halfling"] = new("hobbit-dwelling", "#647033"),
        ["human"] = new("character", "#76503a"),
        ["leshy"] = new("tree-face", "#3f6a35"),
        ["orc"] = new("orc-head", "#4c6136"),
        ["smallfolk"] = new("hobbit-dwelling", "#647033"),
        ["tiefling"] = new("devil-mask", "#7c2436"),
    };

    private static readonly GameArt Humanoid = new("hooded-figure", "#4d4238");

    // In this order: a creature with several traits (Four Degrees) is drawn as the first of them here.
    private static readonly (string Type, GameArt Art)[] Creatures =
    [
        ("dragon", new("spiked-dragon-head", "#7c2b1c")),
        ("undead", new("shambling-zombie", "#4a5360")),
        ("fiend", new("daemon-skull", "#6e1f28")),
        ("celestial", new("angel-wings", "#8a6a24")),
        ("fey", new("fairy", "#6a4180")),
        ("elemental", new("fluffy-flame", "#96451b")),
        ("construct", new("rock-golem", "#5f5a50")),
        ("ooze", new("slime", "#56702f")),
        ("plant", new("carnivorous-plant", "#3b6338")),
        ("aberration", new("eyestalk", "#57367a")),
        ("monstrosity", new("hydra", "#70443a")),
        ("giant", new("ogre", "#6b5335")),
        ("beast", new("wolf-head", "#5e4a30")),
        ("animal", new("wolf-head", "#5e4a30")),
        ("humanoid", Humanoid),
    ];

    /// <summary>A people or a creature no symbol above fits.</summary>
    private static readonly GameArt AnyPeople = new("hooded-figure", "#5e4a36"), AnyCreature = new("hydra", "#4d4238");

    // The first word that ends a word of the entry's id, or else of its category, wins: "bow" is in "longbow" and not in "bowl". The narrow ones come before the wide ones.
    private static readonly (string Word, string Icon)[] Items =
    [
        ("ammunition", "arrow-flights"), ("quiver", "quiver"), ("bullets", "arrow-flights"),
        // What a thing is before what it does: a wand of lightning bolts, a staff of fire, a hammer of thunderbolts.
        ("quarterstaff", "bo"), ("sling-staff", "sling"), ("wand", "crystal-wand"), ("staff", "wizard-staff"), ("rod", "wizard-staff"), ("hammer", "warhammer"), ("shield", "checked-shield"),
        ("arrows", "arrow-flights"), ("arrow-of", "arrow-flights"), ("bolts", "arrow-flights"), ("spikes", "knapsack"), ("brazier", "fluffy-flame"),
        ("crossbow", "crossbow"), ("arbalest", "crossbow"), ("bow", "bow-arrow"),
        ("greataxe", "battle-axe"), ("axe", "war-axe"), ("hatchet", "war-axe"), ("halberd", "sharp-halberd"), ("glaive", "sharp-halberd"),
        ("dagger", "plain-dagger"), ("dart", "plain-dagger"), ("javelin", "stone-spear"), ("spear", "stone-spear"), ("pike", "stone-spear"), ("lance", "stone-spear"),
        ("trident", "trident"), ("greatsword", "two-handed-sword"), ("sword", "broadsword"), ("scimitar", "broadsword"), ("rapier", "broadsword"),
        ("maul", "warhammer"), ("mace", "flanged-mace"), ("morningstar", "flanged-mace"), ("flail", "flail"),
        ("war-pick", "war-pick"), ("whip", "whip"), ("sling", "sling"), ("club", "wood-club"),
        ("buckler", "round-shield"), ("chain-mail", "chain-mail"), ("chain-shirt", "chain-mail"), ("ring-mail", "chain-mail"),
        ("scale-mail", "scale-mail"), ("leather", "leather-armor"), ("breastplate", "breastplate"), ("plate", "breastplate"),
        ("helm", "visored-helm"), ("gauntlet", "gauntlet"), ("gloves", "gloves"), ("boots", "leather-boot"), ("cloak", "cloak"), ("robe", "robe"),
        ("amulet", "gem-pendant"), ("necklace", "gem-pendant"), ("periapt", "gem-pendant"), ("talisman", "gem-pendant"), ("crown", "crown"),
        ("poison", "poison-bottle"), ("venom", "poison-bottle"), ("holy-water", "potion-ball"), ("acid", "potion-ball"), ("fire", "potion-ball"), ("antitoxin", "potion-ball"),
        ("potion", "health-potion"), ("elixir", "health-potion"), ("oil", "potion-ball"), ("vial", "potion-ball"),
        ("spellbook", "spell-book"), ("book", "spell-book"), ("tome", "spell-book"), ("manual", "spell-book"), ("scroll", "tied-scroll"), ("map", "treasure-map"), ("paper", "tied-scroll"),
        ("parchment", "tied-scroll"), ("backpack", "backpack"), ("pack", "backpack"), ("bag", "knapsack"), ("sack", "knapsack"), ("pouch", "knapsack"),
        ("torch", "torch"), ("candle", "candle-light"), ("lantern", "lantern-flame"), ("lamp", "lantern-flame"), ("rope", "rope-coil"), ("tent", "camping-tent"), ("bedroll", "camping-tent"),
        ("thieves", "lockpicks"), ("block-and-tackle", "rope-coil"), ("lock", "padlock"), ("manacles", "manacles"), ("chest", "chest"), ("rations", "meat"),
        ("instrument", "lyre"), ("flute", "flute"), ("lute", "lyre"), ("lyre", "lyre"), ("drum", "drum"), ("healer", "first-aid-kit"),
        ("boat", "sailboat"), ("ship", "sailboat"), ("galley", "sailboat"), ("horse", "horse-head"), ("mount", "horse-head"), ("vehicle", "old-wagon"), ("cart", "old-wagon"), ("wagon", "old-wagon"),
        ("foci", "crystal-wand"), ("focus", "crystal-wand"), ("tools", "anvil"), ("supplies", "anvil"), ("toolkit", "anvil"),
        ("weapon", "crossed-swords"), ("armor", "breastplate"), ("wondrous", "crystal-ball"),
    ];

    /// <summary>The picture of a Library entry, or null when its kind has none (a rule, a feat). <paramref name="entry"/> is the entry as its pack wrote it: a translated one names its creature
    /// type in the reader's language.</summary>
    public static GameArt? For(ContentEntry entry) => entry.Type.ToLowerInvariant() switch
    {
        "class" => ForClass(entry.Id),
        "subclass" when Text(entry.Properties, "class") is { } of => ForClass(of),
        "species" or "lineage" or "ancestry" => Peoples.GetValueOrDefault(Slug(entry.Id, "-ancestry")) ?? AnyPeople,
        "monster" or "creature" => ForCreature(entry.Properties) ?? AnyCreature,
        "equipment" or "magic-item" or "weapon" or "armor" or "gear" => ForItem(entry),
        _ => null
    };

    /// <summary>The text key of the plain sentence that says what a class plays like or who a people are, for the classes and peoples drawn here; null for any other entry.</summary>
    public static string? LineKey(ContentEntry entry) => entry.Type.ToLowerInvariant() switch
    {
        "class" when Classes.ContainsKey(Slug(entry.Id, "-class")) => "Actor.Plays." + Slug(entry.Id, "-class"),
        "species" or "lineage" or "ancestry" when Peoples.ContainsKey(Slug(entry.Id, "-ancestry")) => "Actor.People." + Slug(entry.Id, "-ancestry"),
        _ => null
    };

    public static GameArt ForClass(string id) => Classes.GetValueOrDefault(Slug(id, "-class")) ?? AnyClass;

    /// <summary>By creature type (5E, Black Flag) or by the first known trait (Four Degrees).</summary>
    public static GameArt? ForCreature(IReadOnlyDictionary<string, object> properties)
    {
        // "swarm of tiny beasts" is drawn as beasts.
        var type = (Text(properties, "creatureType") ?? string.Empty).ToLowerInvariant();
        var traits = properties.TryGetValue("traits", out var value) && value is System.Collections.IEnumerable list and not string
            ? list.Cast<object?>().Select(t => t?.ToString()?.ToLowerInvariant()).ToHashSet()
            : [];
        return Creatures.FirstOrDefault(c => type.Contains(c.Type) || traits.Contains(c.Type)).Art;
    }

    private static GameArt ForItem(ContentEntry entry)
    {
        var id = Slug(entry.Id) + "-";
        var category = Slug((Text(entry.Properties, "category") ?? string.Empty) + " " + entry.Type) + "-";
        var icon = Items.FirstOrDefault(i => Has(id, i.Word)).Icon
            // "string" and "spring" end with "ring", so it is matched as a whole word.
            ?? (id.Split('-').Contains("ring") || category.StartsWith("ring", StringComparison.Ordinal) ? "ring" : null)
            ?? Items.FirstOrDefault(i => Has(category, i.Word)).Icon
            ?? "knapsack";
        return new(icon, Things);
    }

    /// <summary>Whether a word of <paramref name="slug"/>, which ends in a dash, ends in <paramref name="word"/> or its plural.</summary>
    private static bool Has(string slug, string word)
    {
        for (var at = slug.IndexOf(word, StringComparison.Ordinal); at >= 0; at = slug.IndexOf(word, at + 1, StringComparison.Ordinal))
        {
            var end = at + word.Length;
            if (slug[end] == '-' || (slug[end] == 's' && slug[end + 1] == '-')) return true;
        }

        return false;
    }

    /// <summary>Every picture there is, for the test that each has its file.</summary>
    public static IEnumerable<string> Icons =>
        Classes.Values.Append(AnyClass).Append(AnyPeople).Append(AnyCreature).Concat(Peoples.Values).Concat(Creatures.Select(c => c.Art)).Select(a => a.Icon)
            .Concat(Items.Select(i => i.Icon)).Append("ring").Append("knapsack").Distinct();

    private static string? Text(IReadOnlyDictionary<string, object> properties, string key) =>
        properties.TryGetValue(key, out var value) && value?.ToString() is { Length: > 0 } text ? text : null;

    private static string Slug(string id, string? suffix = null)
    {
        var slug = id.Trim().ToLowerInvariant().Replace(' ', '-').Replace('_', '-');
        return suffix != null && slug.EndsWith(suffix, StringComparison.Ordinal) ? slug[..^suffix.Length] : slug;
    }
}
