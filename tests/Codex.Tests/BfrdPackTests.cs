using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Systems;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests;

/// <summary>What the BFRD importer wrote, on the real pack: a character of each class at levels 1 and 8 builds without a warning, and the spells and
/// creatures have what the sheet and the table read.</summary>
public class BfrdPackTests : IAsyncLifetime
{
    private readonly ContentRegistry _registry = new();
    private readonly PluginLoader _loader;

    public BfrdPackTests() => _loader = new PluginLoader(NullLogger<PluginLoader>.Instance, new ComponentRegistry(), new YamlContentPackLoader(_registry));

    public async Task InitializeAsync() => await _loader.LoadAndInitializeAsync(TestPaths.ContentRoot);

    public Task DisposeAsync() => Task.CompletedTask;

    private ContentEntry Entry(string type, string id) => _registry.GetEntries("bfrd", type).Single(e => e.Id == id);

    private static List<object> Of(params string[] values) => values.Cast<object>().ToList();

    private (Dictionary<string, object> Sheet, SheetEvaluation Evaluation) Build(int level, Action<Dictionary<string, object>> choices)
    {
        var engine = new SheetRuleEngine(_loader.GetDefinition("bfrd")!, new Resolver(_registry));
        var sheet = new Dictionary<string, object>();
        engine.InitializeSheet(sheet);
        sheet["level"] = (long)level;
        choices(sheet);
        engine.Recompute(sheet);
        return (sheet, engine.Recompute(sheet));
    }

    private static void Fighter(Dictionary<string, object> sheet)
    {
        (sheet["class"], sheet["lineage"], sheet["heritage"], sheet["background"], sheet["backgroundTalent"]) = ("fighter", "human", "cottage", "soldier", "field-medic");
        (sheet["base_str"], sheet["base_dex"], sheet["base_con"], sheet["base_int"], sheet["base_wis"], sheet["base_cha"]) = (16L, 14L, 14L, 10L, 13L, 8L);
        sheet["attrMethod"] = "standard-array";
        sheet["choice__fighter__class-skills"] = Of("athletics", "perception");
        sheet["choice__soldier__background-skills"] = Of("medicine", "survival");
        sheet["choice__cottage__homesteader"] = Of("nature");
        sheet["choice__human__ambitious-skill"] = Of("stealth");
        sheet["choice__human__ambitious-talent"] = Of("combat-conditioning");
    }

    private static void Wizard(Dictionary<string, object> sheet)
    {
        (sheet["class"], sheet["lineage"], sheet["heritage"], sheet["background"], sheet["backgroundTalent"]) = ("wizard", "dwarf", "cosmopolitan", "scholar", "polyglot");
        (sheet["base_str"], sheet["base_dex"], sheet["base_con"], sheet["base_int"], sheet["base_wis"], sheet["base_cha"]) = (8L, 14L, 14L, 16L, 13L, 10L);
        sheet["attrMethod"] = "standard-array";
        sheet["choice__wizard__class-skills"] = Of("arcana", "investigation");
        sheet["choice__scholar__background-skills"] = Of("nature", "religion");
        sheet["cantrips"] = Of("fire-bolt", "light", "mage-hand");
        sheet["spells"] = Of("magic-missile", "shield", "sleep", "burning-hands");
        sheet["rituals"] = Of("alarm");
    }

    private static void AssertClean(SheetEvaluation evaluation)
    {
        Assert.Equal("", string.Join("; ", evaluation.Violations.Select(v => $"{v.FieldKey}: {v.Message}")));
        Assert.Equal("", string.Join("; ", evaluation.Warnings.Select(v => $"{v.FieldKey}: {v.Message}")));
        Assert.Empty(evaluation.PendingChoices.Select(c => c.Key));
    }

    [Fact]
    public void AFighter_OfLevel1()
    {
        var (sheet, evaluation) = Build(1, Fighter);

        AssertClean(evaluation);
        Assert.Equal(14, YamlValues.GetInt(sheet, "HP_Max")); // 10, Constitution 2, the talent's 2
        Assert.Equal(new[] { "athletics", "medicine", "nature", "perception", "stealth", "survival" }, evaluation.Skills.Where(s => s.Proficient).Select(s => s.Key).Order());
        Assert.Superset(new HashSet<string> { "Ambitious", "Combat Conditioning", "Field Medic", "Homesteader", "Last Stand", "Martial Action" }, Features(evaluation).ToHashSet());
        Assert.DoesNotContain("Action Surge", Features(evaluation));
    }

    [Fact]
    public void AFighter_OfLevel8()
    {
        var (sheet, evaluation) = Build(8, s =>
        {
            Fighter(s);
            s["subclass"] = "weapon-master";
            s["improvements"] = Of("ability-improvement|str:2", "ability-and-talent|con:1", "ability-and-talent|con:1");
            s["choice__ability-and-talent__improvement-talent"] = Of("athletic");
            s["choice__ability-and-talent#2__improvement-talent"] = Of("vanguard");
        });

        AssertClean(evaluation);
        Assert.Equal(2, Convert.ToInt32(evaluation.Derived["attacks"]));
        Assert.Equal(YamlValues.GetInt(sheet, "HP_Max"), 10 + (7 * 6) + (8 * 3) + (8 * 2)); // Constitution 16 by now
        Assert.True(evaluation.Skills.Single(s => s.Key == "athletics").Expert);
        Assert.Superset(new HashSet<string> { "Action Surge", "Mastery", "Stunts", "Deadly Flourish", "Multiattack (2/Attack Action)" }, Features(evaluation).ToHashSet());
        Assert.DoesNotContain("Multiattack (3/Attack Action)", Features(evaluation));
        Assert.Equal(4, Uses(evaluation, "stunts"));
        Assert.Equal(1, Uses(evaluation, "action-surge"));
    }

    [Fact]
    public void AWizard_OfLevel1()
    {
        var (sheet, evaluation) = Build(1, Wizard);

        AssertClean(evaluation);
        Assert.Equal(9, YamlValues.GetInt(sheet, "HP_Max")); // 6, Constitution 2, the dwarf's 1
        Assert.Equal(2, YamlValues.GetInt(sheet, "slots_1_Max"));
        Assert.Contains(evaluation.Skills, s => s is { Key: "history", Proficient: true });
    }

    [Fact]
    public void AWizard_OfLevel8_WhoseTalentGivesACantripMoreThanTheClass()
    {
        var (sheet, evaluation) = Build(8, s =>
        {
            Wizard(s);
            s["subclass"] = "battle-mage";
            s["improvements"] = Of("ability-improvement|int:2", "ability-and-talent|int:1");
            s["choice__ability-and-talent__improvement-talent"] = Of("arcanist");
            s["choice__arcanist__arcanist-cantrip"] = Of("ray-of-frost");
            s["cantrips"] = Of("fire-bolt", "light", "mage-hand", "message");
            s["spells"] = Of("magic-missile", "shield", "misty-step", "fireball", "greater-invisibility");
            s["rituals"] = Of("alarm", "magic-mouth", "tiny-hut", "identify");
        });

        AssertClean(evaluation);
        Assert.Equal(new int?[] { 4, 3, 3, 2 }, Enumerable.Range(1, 4).Select(n => YamlValues.GetInt(sheet, $"slots_{n}_Max")));
        Assert.True(evaluation.Skills.Single(s => s.Key == "arcana").Expert);
        Assert.Equal(3, Uses(evaluation, "spell-ward"));
        Assert.Equal(4, Uses(evaluation, "magic-sense"));
        Assert.Contains("ray-of-frost", ((IEnumerable<object>)sheet["grantedSpells"]).Select(x => x.ToString()));
    }

    // ---- What the table reads ----

    [Fact]
    public void Spells_CarryWhatTheyRoll()
    {
        Assert.Equal(new Dictionary<string, object> { ["save"] = "dex", ["damage"] = "8d6", ["damageType"] = "Fire", ["perSlot"] = "1d6" }, Entry("spell", "fireball").Properties["use"]);
        var bolt = (IReadOnlyDictionary<string, object>)Entry("spell", "fire-bolt").Properties["use"];
        Assert.Equal("ranged", bolt["attack"]);
        Assert.Equal("4d10", ((IReadOnlyDictionary<string, object>)bolt["atLevels"])["17"]);
    }

    [Fact]
    public void ACreature_HasTheNumbersAndTheSectionsOfItsStatBlock()
    {
        var goblin = Entry("monster", "goblin").Properties;
        Assert.Equal((15L, 12L, 4L, -1L, 9L, 14L), (goblin["armorClass"], goblin["hitPoints"], goblin["dexterity"], goblin["wisdom"], goblin["perception"], goblin["stealth"]));
        Assert.False(goblin.ContainsKey("skills")); // 9 and 14 are its Wisdom and Dexterity, no more

        var aboleth = Entry("monster", "aboleth").Properties;
        Assert.Equal("Perception +10", aboleth["skills"]);
        Assert.Equal(5900L, aboleth["xp"]);
        Assert.Equal(new[] { "Detect", "Swim", "Slime Drain (Costs 2 Actions)" }, ((IEnumerable<object>)aboleth["legendaryActions"]).Select(a => ((IReadOnlyDictionary<string, object>)a)["name"]));
    }

    [Fact]
    public void EveryLineageAndHeritage_BuildsACharacter_WithTheSkillsItGives()
    {
        Assert.Equal(["beastkin", "dwarf", "elf", "human", "orc", "smallfolk"], _registry.GetEntries("bfrd", "lineage").Select(e => e.Id).Order());
        Assert.Equal(["cosmopolitan", "cottage", "diaspora", "grove", "nomadic", "slayer", "stone", "supplicant", "wildlands"], _registry.GetEntries("bfrd", "heritage").Select(e => e.Id).Order());

        var given = new Dictionary<string, string?>
        {
            ["cosmopolitan"] = "history", ["cottage"] = "nature", ["diaspora"] = "history", ["grove"] = null, ["nomadic"] = "survival", ["slayer"] = "intimidation", ["stone"] = null, ["supplicant"] = "insight", ["wildlands"] = "animal-handling"
        };
        foreach (var (heritage, skill) in given)
        {
            var (_, evaluation) = Build(1, s =>
            {
                Fighter(s);
                (s["lineage"], s["heritage"]) = ("elf", heritage);
                foreach (var key in s.Keys.Where(k => k.StartsWith("choice__human", StringComparison.Ordinal) || k.StartsWith("choice__cottage", StringComparison.Ordinal)).ToList()) s.Remove(key);
                s["choice__soldier__background-skills"] = Of("medicine", heritage == "nomadic" ? "athletics" : "survival");
                s["choice__fighter__class-skills"] = Of("acrobatics", "perception");
                if (heritage == "cottage") s["choice__cottage__homesteader"] = Of("nature");
                if (heritage == "supplicant") s["choice__supplicant__supplicant"] = Of("insight");
            });

            AssertClean(evaluation);
            if (skill != null) Assert.True(evaluation.Skills.Single(s => s.Key == skill).Proficient, heritage);
        }
    }

    [Fact]
    public void ANaturalAdaptation_IsChosen_AndCounts()
    {
        (Dictionary<string, object> Sheet, SheetEvaluation Evaluation) With(string lineage, string adaptation) => Build(1, s =>
        {
            Fighter(s);
            s["lineage"] = lineage;
            foreach (var key in s.Keys.Where(k => k.StartsWith("choice__human", StringComparison.Ordinal)).ToList()) s.Remove(key);
            s["choice__beastkin__animal-instinct"] = Of("survival");
            s["choice__soldier__background-skills"] = Of("medicine", "athletics");
            s["choice__fighter__class-skills"] = Of("acrobatics", "perception");
            s[$"choice__{lineage}__natural-adaptation"] = Of(adaptation);
        });

        var gnome = With("smallfolk", "Gnomish");
        Assert.Contains("minor-illusion", ((IEnumerable<object>)gnome.Sheet["grantedSpells"]).Select(x => x.ToString()));
        Assert.Equal(60, Convert.ToInt32(gnome.Evaluation.Derived.GetValueOrDefault("darkvision") ?? gnome.Sheet["darkvision"]));
        Assert.Equal("Small", gnome.Sheet["size"]);
        Assert.Equal(1, Uses(gnome.Evaluation, "grounded"));

        Assert.Contains(With("beastkin", "Sturdy").Evaluation.Features, f => f.Name == "Natural Adaptation: Sturdy");
    }

    [Fact]
    public void EverySpellAndCreatureOfTheDocument_IsThere()
    {
        Assert.Equal(316, _registry.GetEntries("bfrd", "spell").Count());
        Assert.Equal(360, _registry.GetEntries("bfrd", "monster").Count());

        // The first spell stands higher on its page than the title, and was once read as the end of Acid Splash.
        Assert.Equal("Abjuration", Entry("spell", "aid").Properties["school"]);
        Assert.DoesNotContain("Casting Time", Entry("spell", "acid-splash").Description);
    }

    [Fact]
    public void ACreature_HasTheNameItIsCalledBy_NotTheOneItIsSortedUnder()
    {
        var names = _registry.GetEntries("bfrd", "monster").Select(e => e.Name).ToHashSet();
        Assert.Superset(new HashSet<string> { "Dire Wolf", "Giant Centipede", "Giant Wolf Spider", "Swarm of Bats", "War Horse" }, names);
        Assert.DoesNotContain(names, n => n.Contains(','));
    }

    [Fact]
    public void ACreature_HasTheProficiencyBonusOfItsChallengeRating()
    {
        Assert.Equal((2L, 4L, 9L), (Entry("monster", "goblin").Properties["proficiencyBonus"], Entry("monster", "aboleth").Properties["proficiencyBonus"], Entry("monster", "tarrasque").Properties["proficiencyBonus"]));
    }

    [Fact]
    public void AResistanceToNonmagicalAttacks_IsNotOneToEveryAttack()
    {
        var ghost = ((IEnumerable<object>)Entry("monster", "ghost").Properties["resistances"]).Select(r => r.ToString()).ToList();
        Assert.Contains("bludgeoning, piercing, and slashing from nonmagical attacks", ghost);
        Assert.Contains("fire", ghost);
        Assert.DoesNotContain("bludgeoning", ghost);
    }

    private static int Uses(SheetEvaluation evaluation, string key) => evaluation.Counters.Single(c => c.Feature.Uses!.Key == key).Max;

    private static List<string> Features(SheetEvaluation evaluation) => evaluation.Features.Select(f => f.Name).ToList();

    private sealed class Resolver(ContentRegistry registry) : IEntryResolver
    {
        public ContentEntry? Resolve(string type, string id) => registry.GetEntries("bfrd", type).FirstOrDefault(e => e.Id == id);
        public IEnumerable<ContentEntry> Candidates(string type) => registry.GetEntries("bfrd", type);
    }
}
