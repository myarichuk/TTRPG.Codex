using System.Text.RegularExpressions;
using Codex.ContentImport.Degrees;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests;

/// <summary>
/// Loads the real <c>content/</c> folder and checks the generated <c>rules-core</c> pack of the Four Degrees system (chapter 1 of the book import):
/// its counts, its required fields, its provenance lines, its licence block and that it does not clash with the homebrew pack. The pack is the
/// importer's output, so none of its text is pinned here; the counts come from the document, not from the importer, two ways: the bookmark
/// children of the taken section (46, of which 4 are sidebars) and the entry-header-font count in the taken range (42) agree on the 42 conditions,
///. The rules are the appendix's own intro rule (taken by an `own` path, never dropped) and its two rule sections: 3.
/// The 125 traits (chapter 2) are the glossary's trait definitions. The glossary has no child bookmarks and no entry-header font, so its two counts are the 129 definitions
/// plus the trait lines that only point elsewhere (24), and the occurrences of the trait mark in the range (153); they agree. Four definitions are dropped by redaction rows.
/// </summary>
public class DegreesRulesPackTests : IAsyncLifetime
{
    private const string SystemId = "four-degrees";
    private const string PackId = "four-degrees-rules";
    private const string HomebrewId = "four-degrees-core";

    private readonly ContentRegistry _registry = new();
    private readonly PluginLoader _loader;
    private SystemDefinition _system = null!;

    public DegreesRulesPackTests()
    {
        _loader = new PluginLoader(NullLogger<PluginLoader>.Instance, new ComponentRegistry(), new ShippedPacks(_registry));
    }

    public async Task InitializeAsync()
    {
        await _loader.LoadAndInitializeAsync(TestPaths.ContentRoot);
        _system = _loader.GetDefinition(SystemId)!;
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private static string PackFolder => Path.Combine(TestPaths.ContentRoot, "systems", SystemId, "packs", "rules-core");

    private IEnumerable<ContentEntry> Entries(string type, params string[] packs) => _registry.GetEntries(SystemId, type, new HashSet<string>(packs));

    private IEnumerable<ContentEntry> AllEntries(params string[] packs) => _system.EntityTypes.SelectMany(t => Entries(t.Type, packs));

    [Fact]
    public void LoadsWithoutWarnings()
    {
        Assert.Null(_loader.LoadException);
        Assert.Empty(_loader.LoadWarnings);
        Assert.NotNull(_registry.GetPack(PackId));
    }

    [Theory]
    [InlineData("condition", 42)] // 46 bookmark children minus 4 sidebars, and 42 entry headers in the taken range
    [InlineData("gear", 124)]     // chapter 6b: 124 rows of the gear tables (counted again in EveryGearEntryCarriesItsStatisticsAndTheCountsAreThePinnedOnes)
    [InlineData("rule", 339)]     // leftovers batch 1 adds 29 (4 boxes of the spells chapter's Spellcasting section: the darkness and light and the illusions parts of the box of other spell traits, the spellshape actions and the subtle spells; the holy and unholy and the warden spells parts of the class key terms; 2 wordings of a key term that a class words differently from the trait of that name, the cleric's spellshape and the rogue's flourish (every other repeat of a key term says the same words and is read once); the conditions' appendix's 4 sidebars (groups of conditions, death and dying, gaining and losing actions as Action Changes, redundant conditions) and the armor materials and damaging armor; the skills chapter's 15 sidebars: the improving of skills, the extra preparation, the magical traditions, the recall knowledge skills, falling (as Falling Notes), leap (as Leap Rule, as the pack has a Leap action), forced movement, multiple attacks with athletics, the consumables and ammunition, the formulas (as Crafting Formulas), changing attitudes, commanded animals, examining forgeries, being stealthy and unobservable stealth; the sample characters', settings' and the unreadable (interleaved columns) sidebars are left out); chapter 9b adds 52 (the rules parts of the introduction: see TheIntroductionsRules_AreRulesOfTheirSections_AndTheCountsArePinned); chapter 9 adds 88 (the rules of play: see TheRulesOfPlay_AndTheBasicAndExplorationActions_CarryTheirCountsPinned); chapter 8d adds 22 (9 of the animal companions: the section's lead, the animal companions' own text, the young companions, the types and their Support action, the advancement and its 4 stages; 6 of the familiars: the lead, 3 sections and the intros of the 2 lists of abilities; 7 of the archetypes: the lead and 6 sections, one of them a sub-heading; counted by EveryCompanionFamiliarAbilityAndArchetype_HasItsFields_AndTheCountsArePinned); chapter 8c adds 1 (the witch's lessons: the section's own text and its three tiers, whose headings are paragraphs of the one rule); chapter 8a adds 7 (how a class entry is read: its own text and the sections Playing the Class, Key Attribute (named Class Key Attribute: the skills chapter has a rule of that title), Hit Points, Initial Proficiencies, Advancement Table and Class Features; the class summaries are left out); chapter 7b adds 7 (the versatile heritages' own text, its two sections about limits and about playing one, the mixed-ancestry introduction, the backgrounds' introduction, the languages' own text and the sign language); chapter 7a adds 1 (the general rules of an ancestry's entry: its nine children are paragraphs of one rule); chapter 6b adds 16 (the gear's section texts, price tables and the one sidebar the take-list names: 15 sections and the wheelchair rules); chapter 6a adds 38 (see EveryArmorShieldAndWeaponCarriesItsStatisticsAndTheCountsAreThePinnedOnes): the chapter's own text, 7 more sections' own text (5 with children, Shields and Attack Rolls), 12 of their
                                  // children, Price, Item Level and Shoddy Items, 3 armor rules, the 3 statistics sections (their children are paragraphs), 6 of the weapon rules, the weapon traits and the kinds of ammunition. Before that: chapter 1: the appendix's own intro rule, condition values, overriding conditions (3); chapter 4: the chapter's own introduction, the checks' own text, 4 sections of the checks,
                                  // 17 skills' descriptions, the lead of the skills, 2 subsections of Performance, 4 of the general actions, one of Crafting and the income table (33); chapter 7: the chapter's
                                  // own introduction, the 15 spellcasting sections (6 of them with their own text before their children), their 17 children, and two boxes among the spells (35); and the
                                  // rules of casting a ritual: the section's own text, its 5 children (the checks section holds the secondary checks) and the box of costs by creature level among the rituals (7)
    [InlineData("spell", 490)]    // chapter 7: 325 spell headers = 325 trait lines = 325 traditions lines, and the four tradition lists name the same (name, rank) pairs; one spell is dropped by a redaction row (324);
                                  // 147 focus spells and focus cantrips (147 headers = 147 trait lines = 147 level markers, 59 group headings = 59 bookmarks); 19 rituals (19 headers, and the book's list by rank names them)
    [InlineData("action", 86)]    // chapter 9 adds 36 (16 basic actions, 10 specialty basic actions and 10 exploration activities, each a heading with an action icon or a trait line); chapter 4: the 23 bookmark children (6 general actions and 17 skills) are the 6 action headings and 17 skill headings of their ranges; 50 action headings in all,
                                  // 48 trait lines and 29 action icons (two jumps have no trait line, the activities have no icon), and the overview table of actions lists the same 50 (name, proficiency) pairs
    [InlineData("armor", 16)]     // chapter 6a: 12 suits of armor (13 rows of the two armor tables, less the row for wearing none, against 12 descriptions) and 4 shields (4 rows, 4 descriptions)
    [InlineData("weapon", 83)]    // chapter 6a: 84 rows of the weapon tables, less the alchemical bomb (the gear chapter's) = 83; 87 descriptions, less the bomb and the 4 kinds of ammunition, plus the fist's row, which has none = 83
    [InlineData("language", 9)]   // leftovers batch 3: the two tables of languages at the end of the languages section list 24 (11 common and 13 uncommon); 15 are dropped by redaction rows (not plainly generic names) and 9 ship (see TheLanguagesAreRulesOfTheirCategory_AndTheNineLanguagesAreThePinnedOnes)
    [InlineData("background", 40)] // chapter 7b: 40 headings that end in the background word, 40 sentences that open a background's rules and 40 that grant a skill feat; the chapter prints no list of them
    [InlineData("heritage", 49)]  // chapter 7b adds the 4 versatile heritages (two kinds, and the two of the mixed-ancestry section: 4 lore bookmark pairs, 4 heritage bookmarks); chapter 7a: the bookmark children of the eight heritages sections (5, 6, 5, 5, 6, 2, 9 and 7) are the heritage headings of their ranges, and the entries parsed
    [InlineData("companion", 16)] // chapter 8d: 19 headings in the entry-header font under the animal companions' section, 16 of them with a line of attribute modifiers, hit points, a support benefit and an advanced maneuver (the 3 others are rules)
    [InlineData("familiar-ability", 31)] // chapter 8d: 21 familiar abilities and 10 master abilities, each counted by its bold name, by the shape of its line and as an entry
    [InlineData("archetype", 8)]  // chapter 8d: the 8 sections of the archetypes, one for each class of the book
    [InlineData("feat", 887)]     // chapter 8d adds the 57 feats of the 8 archetypes (9, 7, 8, 6, 5, 7, 7 and 8: the dedication feat and the others, each a header, a trait line and a level marker); chapter 8c adds the 144 class feats of the ranger (61), the witch (39) and the wizard (44), counted like the others (see TheRangerTheWitchAndTheWizard_CarryTheirFeatureRows_Subclasses_AndFeats_AsPinned). Chapter 8b adds the 201 class feats of the bard (69), the cleric (69) and the druid (63), counted like the others (see TheSpellcastersCarryTheirTables_FeatureRows_Subclasses_AndFeats_AsPinned). Chapter 8a adds the 173 class feats of the fighter (92) and the rogue (81): feat headers = trait lines = level markers = the printed list of the class's feats (EveryClassCarriesItsStatisticsAndFeatureRows_AndTheCountsAreThePinnedOnes); chapter 7b adds the 43 feats of the versatile heritages (EveryVersatileHeritageHasItsFeats_AndEveryBackgroundItsFields); chapter 7a adds the 143 ancestry feats (EveryAncestryFeatSitsUnderItsLevelBand_AndTheCountsAreThePinnedOnes); chapter 3: Chapter 5 of the book has no child bookmarks, so its entries are counted from the document three ways: the 126 header-font blocks that end in the
                                  // type's word and a level, the 126 trait-line blocks (one follows each header) and the 126 level markers read line by line. They agree, so no countsDiffer reason.
    [InlineData("trait", 164)]    // leftovers batch 1 adds 39: 23 of the weapon traits (the monk's says only who learns them, so it is no trait) and 4 of the armor traits (the definitions in the rules of the weapons' and armor's traits, which stay; disarm, shove and trip are left in the rule, as an action of the same name has the id), 4 of the spell traits (minion, morph, polymorph, summoned) and 8 of the class key terms (composition, debilitation, flourish, hex, press, sanctified, spellshape, stance); chapter 2: chapter 2: the glossary's trait definitions. The importer finds 129 definitions and 24 trait lines that only point to a page or another book
                                  // (153), and reads 153 occurrences of the trait mark in the range: the two counts agree, so no countsDiffer reason is needed.
                                  // Four definitions are dropped by redaction rows (names the setting invented), so the pack holds 125.
    public void ThePackHasItsCounts_AndRequiredFields(string type, int expected)
    {
        var entries = Entries(type, PackId).ToList();

        Assert.Equal(expected, entries.Count);
        Assert.All(entries, e =>
        {
            Assert.False(string.IsNullOrWhiteSpace(e.Id));
            Assert.False(string.IsNullOrWhiteSpace(e.Name), e.Id);
            Assert.False(string.IsNullOrWhiteSpace(e.Description), e.Id);
            if (type == "rule") Assert.False(string.IsNullOrWhiteSpace(e.Properties["category"] as string), e.Id);
        });
    }

    [Fact]
    public void EveryFeatCarriesItsLevelAndTraits_AndTheLevelsAreThePinnedOnes()
    {
        // The feats of chapter 5; the ancestry feats of chapter 2 have their own test.
        var feats = Entries("feat", PackId).Where(f => f.Source!.StartsWith("pc > Chapter 5", StringComparison.Ordinal)).ToList();
        var traitKeys = Entries("trait", PackId).Select(e => e.Id).ToHashSet();

        Assert.Equal(126, feats.Count);
        Assert.All(feats, f =>
        {
            Assert.True(f.Properties.TryGetValue("level", out var level) && level is long and >= 1, f.Id);
            var traits = Assert.IsAssignableFrom<IEnumerable<object>>(f.Properties["traits"]).Select(t => (string)t).ToList();
            Assert.NotEmpty(traits);
            Assert.All(traits, t => Assert.Matches("^[a-z]+$", t));
            if (f.Properties.TryGetValue("actions", out var actions)) Assert.Contains((string)actions, new[] { "one", "two", "three", "reaction", "free" });
            foreach (var key in new[] { "prerequisites", "frequency", "trigger", "requirements", "cost", "special" })
            {
                if (f.Properties.TryGetValue(key, out var text)) Assert.False(string.IsNullOrWhiteSpace(text as string), $"{f.Id} {key}");
            }
        });

        // Header levels, counted from the document: 67 first-level feats, then 21, 3, 20, 1 and 14.
        Assert.Equal(new long[] { 1, 2, 3, 7, 11, 15 }, feats.Select(f => (long)f.Properties["level"]).Distinct().Order());
        Assert.Equal(new[] { 67, 21, 3, 20, 1, 14 }, new long[] { 1, 2, 3, 7, 11, 15 }.Select(l => feats.Count(f => (long)f.Properties["level"] == l)));

        // A trait line names shipped traits, except the ones the glossary has no definition for (one word on one feat).
        Assert.Single(feats.SelectMany(f => ((IEnumerable<object>)f.Properties["traits"]).Select(t => (string)t)).Where(t => !traitKeys.Contains(t)).Distinct());
    }

    private static readonly string[] AncestryKeys = { "dwarf", "elf", "gnome", "goblin", "halfling", "human", "leshy", "orc" };

    private static string[] Words(ContentEntry e, string key) => ((IEnumerable<object>)e.Properties[key]).Select(o => (string)o).ToArray();

    /// <summary>
    /// The eight ancestries (chapter 7a): the book's table of contents names the same eight, which the importer compares as a set. An ancestry whose name is a shipped trait's id takes the suffix of its type (all eight do).
    /// The numbers are the statistics box of each, as the generated file holds them; the box's list of languages to choose from is left out (the names are the languages chapter's), so only the fixed languages and
    /// the count of extra ones are fields.
    /// </summary>
    [Fact]
    public void EveryAncestryCarriesItsStatistics_AndTheCountsAreThePinnedOnes()
    {
        var ancestries = Entries("ancestry", PackId).OrderBy(e => e.Id, StringComparer.Ordinal).ToList();
        Assert.Equal(AncestryKeys.Select(k => k + "-ancestry"), ancestries.Select(a => a.Id));
        Assert.All(ancestries, a => Assert.Equal($"pc > Chapter 2: Ancestries & Backgrounds > {a.Name}", a.Source));

        var expected = new (long Hp, string Size, long Speed, string[] Boosts, string[] Languages, long Extra, string[] Traits, string[] Specials)[]
        {
            (10, "Medium", 20, new[] { "con", "wis", "free", "-cha" }, new[] { "common", "dwarven" }, 0, new[] { "dwarf", "humanoid" }, new[] { "darkvision", "clan-dagger" }),
            (6, "Medium", 30, new[] { "dex", "int", "free", "-con" }, new[] { "common", "elven" }, 0, new[] { "elf", "humanoid" }, new[] { "low-light-vision" }),
            (8, "Small", 25, new[] { "con", "cha", "free", "-str" }, new[] { "common", "fey", "gnomish" }, 0, new[] { "gnome", "humanoid" }, new[] { "low-light-vision" }),
            (6, "Small", 25, new[] { "dex", "cha", "free", "-wis" }, new[] { "common", "goblin" }, 0, new[] { "goblin", "humanoid" }, new[] { "darkvision" }),
            (6, "Small", 25, new[] { "dex", "wis", "free", "-str" }, new[] { "common", "halfling" }, 0, new[] { "halfling", "humanoid" }, new[] { "keen-eyes" }),
            (8, "Medium", 25, new[] { "free", "free" }, new[] { "common" }, 1, new[] { "human", "humanoid" }, Array.Empty<string>()),
            (8, "Small", 25, new[] { "con", "wis", "free", "-int" }, new[] { "common", "fey" }, 0, new[] { "leshy", "plant" }, new[] { "low-light-vision", "plant-nourishment" }),
            (10, "Medium", 25, new[] { "free", "free" }, new[] { "common", "orcish" }, 0, new[] { "orc", "humanoid" }, new[] { "darkvision" }),
        };
        for (var i = 0; i < ancestries.Count; i++)
        {
            var (hp, size, speed, boosts, languages, extra, traits, specials) = expected[i];
            var a = ancestries[i];
            Assert.Equal(hp, Convert.ToInt64(a.Properties["hp"]));
            Assert.Equal(size, (string)a.Properties["size"]);
            Assert.Equal(speed, Convert.ToInt64(a.Properties["speed"]));
            Assert.Equal(boosts, Words(a, "boosts"));
            Assert.Equal(languages, Words(a, "languages"));
            Assert.Equal(extra, Convert.ToInt64(a.Properties["extraLanguages"]));
            Assert.Equal(traits, Words(a, "traits"));
            if (specials.Length == 0)
            {
                Assert.False(a.Properties.ContainsKey("specialAbilities"));
                Assert.True(string.IsNullOrWhiteSpace(a.Description)); // the human box prints no ability: the description holds only rules text
            }
            else
            {
                Assert.Equal(specials, Words(a, "specialAbilities"));
                Assert.All(specials, s => Assert.Contains("**", a.Description!)); // each ability is a bold run-in heading of the description
            }
        }

        // The boosts are the engine's shape: a flaw has a leading minus, and every ancestry has two boosts or three and a flaw.
        Assert.All(ancestries, a => Assert.Contains(Words(a, "boosts").Length, new[] { 2, 4 }));
        Assert.Equal(6, ancestries.Count(a => Words(a, "boosts").Count(b => b.StartsWith('-')) == 1));
    }

    /// <summary>The heritages (chapter 7a): 5, 6, 5, 5, 6, 2, 9 and 7 under the eight ancestries, as the bookmark children of the heritages sections count them.</summary>
    [Fact]
    public void EveryHeritageNamesItsAncestry_AndTheCountsAreThePinnedOnes()
    {
        // The heritages of the ancestries; the versatile heritages (chapter 7b) name no ancestry and have their own test.
        var heritages = Entries("heritage", PackId).Where(h => h.Properties.ContainsKey("ancestry")).ToList();
        var ancestries = Entries("ancestry", PackId).Select(a => a.Id).ToHashSet();

        Assert.Equal(45, heritages.Count);
        Assert.Equal(4, Entries("heritage", PackId).Count(h => !h.Properties.ContainsKey("ancestry")));
        // The heritage's ancestry is an ancestry entry's id (after the suffix pass), so the sheet's filter (property ancestry equals the sheet's ancestry) finds it.
        Assert.All(heritages, h => Assert.Contains((string)h.Properties["ancestry"], ancestries));
        Assert.Equal(new[] { 5, 6, 5, 5, 6, 2, 9, 7 }, AncestryKeys.Select(k => heritages.Count(h => (string)h.Properties["ancestry"] == k + "-ancestry")));
        Assert.All(heritages, h => Assert.Matches(@"^pc > Chapter 2: Ancestries & Backgrounds > \w+ > \w+ Heritages$", h.Source!));

        // The one heritage the book marks uncommon carries the rarity word as its trait; no other heritage has a trait.
        Assert.Equal(new[] { "jinxed-halfling" }, heritages.Where(h => h.Properties.ContainsKey("traits")).Select(h => h.Id));
        Assert.Equal(new[] { "uncommon" }, Words(heritages.Single(h => h.Id == "jinxed-halfling"), "traits"));

        // The three goblin heritages named by words the setting coined, and the three feats renamed for the same reason, say their new names in plain words.
        Assert.Equal(new[] { "fire-resistant-goblin", "jawed-goblin", "strong-stomached-goblin" }, heritages.Select(h => h.Id).Intersect(new[] { "jawed-goblin", "fire-resistant-goblin", "strong-stomached-goblin" }).Order());
        Assert.Equal(new[] { "fey-realm-adept", "fey-realm-magic", "mournful" }, Entries("feat", PackId).Select(f => f.Id).Intersect(new[] { "fey-realm-magic", "fey-realm-adept", "mournful" }).Order());
    }

    /// <summary>
    /// The ancestry feats (chapter 7a): 143, counted from the document as the feat headers, the trait lines and the level markers of each ancestry (equal in all eight), and the level bands, which are
    /// the bookmark children of each feats section (5 in each). A feat's trait line names its ancestry's key, and its level is the band it sits under (the importer fails on a feat whose printed level is not its band's).
    /// </summary>
    [Fact]
    public void EveryAncestryFeatSitsUnderItsLevelBand_AndTheCountsAreThePinnedOnes()
    {
        // The feats of the eight ancestries (those of the versatile heritages, chapter 7b, are under "Feats" and have their own test).
        var feats = Entries("feat", PackId).Where(f => f.Source!.StartsWith("pc > Chapter 2", StringComparison.Ordinal) && f.Source.EndsWith("Ancestry Feats", StringComparison.Ordinal)).ToList();
        var traitKeys = Entries("trait", PackId).Select(e => e.Id).ToHashSet();

        Assert.Equal(143, feats.Count);
        Assert.All(feats, f => Assert.Matches(@"^pc > Chapter 2: Ancestries & Backgrounds > \w+ > (\w+ )?Ancestry Feats$", f.Source!));
        Assert.All(feats, f => Assert.Single(Words(f, "traits").Intersect(AncestryKeys)));
        Assert.All(feats, f => Assert.Contains((long)f.Properties["level"], new long[] { 1, 5, 9, 13, 17 }));

        // By ancestry (in the order of the ancestries: dwarf, elf, gnome, goblin, halfling, human, leshy, orc) and by level (1, 5, 9, 13, 17).
        var perAncestry = new[] { new[] { 7, 3, 4, 2, 2 }, new[] { 7, 3, 4, 2, 1 }, new[] { 8, 2, 4, 1, 1 }, new[] { 9, 3, 3, 1, 1 }, new[] { 10, 2, 4, 2, 1 }, new[] { 7, 3, 5, 3, 1 }, new[] { 7, 4, 4, 2, 2 }, new[] { 8, 4, 2, 3, 1 } };
        for (var i = 0; i < AncestryKeys.Length; i++)
        {
            var own = feats.Where(f => Words(f, "traits").Contains(AncestryKeys[i])).ToList();
            Assert.Equal(perAncestry[i], new long[] { 1, 5, 9, 13, 17 }.Select(l => own.Count(f => (long)f.Properties["level"] == l)));
        }

        Assert.Equal(new[] { 63, 24, 30, 16, 10 }, new long[] { 1, 5, 9, 13, 17 }.Select(l => feats.Count(f => (long)f.Properties["level"] == l)));
        // 12 with one action, 4 with two, 8 reactions, 6 free actions; the others (113) are not activities.
        Assert.Equal(new[] { 12, 4, 0, 8, 6 }, new[] { "one", "two", "three", "reaction", "free" }.Select(c => feats.Count(f => f.Properties.TryGetValue("actions", out var a) && (string)a == c)));
        Assert.Equal(new[] { 32, 15, 14, 4, 0, 6 }, new[] { "prerequisites", "frequency", "trigger", "requirements", "cost", "special" }.Select(k => feats.Count(f => f.Properties.ContainsKey(k))));
        // The trait lines name shipped traits, except two words the glossary has no definition for: the rarity word and a luck trait that other chapters' entries use too (the polymorph trait is defined by a sidebar of the spells chapter, as a trait entry).
        Assert.Equal(new[] { "fortune", "uncommon" }, feats.SelectMany(f => Words(f, "traits")).Where(t => !traitKeys.Contains(t)).Distinct().Order());
    }

    private static readonly string[] SkillKeys = { "acrobatics", "arcana", "athletics", "crafting", "deception", "diplomacy", "intimidation", "medicine", "nature", "occultism", "performance", "religion", "society", "stealth", "survival", "thievery" };

    private static readonly string[] AttributeWords = { "str", "dex", "con", "int", "wis", "cha" };

    /// <summary>
    /// The versatile heritages (chapter 7b): two kinds and the two of the mixed-ancestry section, which the importer counts from the bookmarks (the overview lists the three sections; the lore, heritage, lineage and level bookmarks of
    /// each), the feat headers, trait lines and level markers (43 in all, equal in each) and the level bands. Each names no ancestry (any ancestry may take one), and its feats carry its key in their trait line. The lineage feats
    /// sit under no level band and are of 1st level. The two mixed-ancestry heritages say what they are in plain words and grant their parent's trait besides their own.
    /// </summary>
    [Fact]
    public void EveryVersatileHeritageHasItsFeats_AndItsOwnKey()
    {
        var heritages = Entries("heritage", PackId).Where(h => !h.Properties.ContainsKey("ancestry")).OrderBy(h => h.Id, StringComparer.Ordinal).ToList();
        Assert.Equal(new[] { "changeling-heritage", "half-elf", "half-orc", "nephilim-heritage" }, heritages.Select(h => h.Id));
        Assert.Equal(new[] { "Changeling", "Half-Elf", "Half-Orc", "Nephilim" }, heritages.Select(h => h.Name));

        // The book marks two of them uncommon; the rarity word is their trait. No other has a trait.
        Assert.Equal(new[] { "changeling-heritage", "nephilim-heritage" }, heritages.Where(h => h.Properties.ContainsKey("traits")).Select(h => h.Id));
        Assert.All(heritages.Where(h => h.Properties.ContainsKey("traits")), h => Assert.Equal(new[] { "uncommon" }, Words(h, "traits")));
        Assert.All(heritages, h => Assert.Matches(@"^pc > Chapter 2: Ancestries & Backgrounds > Versatile Heritages > (Changeling|Nephilim|Mixed Ancestry)$", h.Source!));

        // The traits a heritage grants (read from its own sentence after redaction): its own key last, and a mixed ancestry's parent's before it. The sheet does not read the field yet.
        Assert.Equal(new[] { "changeling" }, Words(heritages[0], "grantsTraits"));
        Assert.Equal(new[] { "elf", "half-elf" }, Words(heritages[1], "grantsTraits"));
        Assert.Equal(new[] { "orc", "half-orc" }, Words(heritages[2], "grantsTraits"));
        Assert.Equal(new[] { "nephilim" }, Words(heritages[3], "grantsTraits"));

        // The feats: 12, 4, 2 and 25, by level (1, 5, 9, 13, 17), and each carries its heritage's key, once.
        var feats = Entries("feat", PackId).Where(f => f.Source!.Contains("> Versatile Heritages >", StringComparison.Ordinal)).ToList();
        Assert.Equal(43, feats.Count);
        Assert.All(feats, f => Assert.Matches(@"^pc > Chapter 2: Ancestries & Backgrounds > Versatile Heritages > (Changeling|Nephilim|Mixed Ancestry) > Feats$", f.Source!));
        Assert.All(feats, f => Assert.Single(Words(f, "traits").Intersect(new[] { "changeling", "half-elf", "half-orc", "nephilim" })));
        var keys = new[] { "changeling", "half-elf", "half-orc", "nephilim" };
        var levels = new long[] { 1, 5, 9, 13, 17 };
        var perKey = new[] { new[] { 7, 2, 2, 1, 0 }, new[] { 2, 2, 0, 0, 0 }, new[] { 2, 0, 0, 0, 0 }, new[] { 11, 5, 4, 3, 2 } };
        for (var i = 0; i < keys.Length; i++)
        {
            var own = feats.Where(f => Words(f, "traits").Contains(keys[i])).ToList();
            Assert.Equal(perKey[i], levels.Select(l => own.Count(f => (long)f.Properties["level"] == l)));
        }

        // The ten lineage feats (4 of the changeling, 6 of the nephilim) are of 1st level and carry the lineage trait; no other feat does.
        var lineages = feats.Where(f => Words(f, "traits").Contains("lineage")).ToList();
        Assert.Equal(new[] { 4, 6 }, new[] { "changeling", "nephilim" }.Select(k => lineages.Count(f => Words(f, "traits").Contains(k))));
        Assert.All(lineages, f => Assert.Equal(1L, (long)f.Properties["level"]));

        // The two mixed-ancestry keys (6 feats) have no trait entry, as the shipped traits do for the other two kinds, (the morph trait has an entry since leftovers batch 1, from a sidebar of the spells chapter): the gap is deliberate and visible here.
        var traitKeys = Entries("trait", PackId).Select(t => t.Id).ToHashSet();
        Assert.Equal(new[] { "half-elf", "half-orc" }, feats.SelectMany(f => Words(f, "traits")).Where(t => !traitKeys.Contains(t)).Distinct().Order());

        // The labelled fields of the feats, as the book prints them, and the one two-action feat.
        Assert.Equal(new[] { 10, 1, 0, 0, 0, 5 }, new[] { "prerequisites", "frequency", "trigger", "requirements", "cost", "special" }.Select(k => feats.Count(f => f.Properties.ContainsKey(k))));
        Assert.Equal(new[] { "divine-wings" }, feats.Where(f => f.Properties.ContainsKey("actions")).Select(f => f.Id));

        // The rules of the section (chapter 7b): its own text, the limits on combining heritages, how to play one (with the lineage feats as a paragraph) and the mixed-ancestry introduction.
        var rules = Entries("rule", PackId).Where(r => r.Source!.Contains("> Versatile Heritages", StringComparison.Ordinal)).Select(r => r.Id).Order().ToList();
        Assert.Equal(new[] { "heritage-limits", "mixed-ancestry", "playing-a-versatile-heritage", "versatile-heritages" }, rules);
    }

    /// <summary>
    /// The backgrounds (chapter 7b): 40, counted from the document as the headings that end in the background word, the sentences that open a background's rules and the sentences that grant its skill feat (the chapter prints no list).
    /// Each has two boosts (one of two attributes and a free one; one has two free ones, the deity's attribute being another entry's), its trained skills (a choice is written a|b), its Lore subject as text, and the id of the
    /// skill feat it grants, which resolves to a feat of the pack. All 40 are common: none has a trait. The sheet's skill list has no Lore, so the subject is shown and not computed.
    /// </summary>
    [Fact]
    public void EveryBackgroundCarriesItsBoostsSkillsLoreAndFeat_AndTheCountsAreThePinnedOnes()
    {
        var backgrounds = Entries("background", PackId).ToList();
        var feats = Entries("feat", PackId).Select(f => f.Id).ToHashSet();

        Assert.Equal(40, backgrounds.Count);
        Assert.All(backgrounds, b => Assert.Equal("pc > Chapter 2: Ancestries & Backgrounds > Backgrounds", b.Source));
        Assert.Empty(backgrounds.Where(b => b.Properties.ContainsKey("traits")));

        // Boosts: 39 with "one of two, and a free one", one with two free ones.
        Assert.All(backgrounds, b => Assert.Equal(2, Words(b, "boosts").Length));
        Assert.Equal(39, backgrounds.Count(b => Regex.IsMatch(Words(b, "boosts")[0], "^(str|dex|con|int|wis|cha)\\|(str|dex|con|int|wis|cha)$") && Words(b, "boosts")[1] == "free"));
        Assert.Equal(new[] { "raised-by-belief" }, backgrounds.Where(b => Words(b, "boosts").All(w => w == "free")).Select(b => b.Id));
        Assert.All(backgrounds.SelectMany(b => Words(b, "boosts")).Where(w => w != "free").SelectMany(w => w.Split('|')), w => Assert.Contains(w, AttributeWords));

        // Trained skills: 39 name some (4 as a choice between skills); the one that does not trains the skill its deity's statistics name.
        var withSkills = backgrounds.Where(b => b.Properties.ContainsKey("skills")).ToList();
        Assert.Equal(39, withSkills.Count);
        Assert.Equal(4, withSkills.Count(b => Words(b, "skills").Any(w => w.Contains('|'))));
        Assert.All(withSkills.SelectMany(b => Words(b, "skills")).SelectMany(w => w.Split('|')), w => Assert.Contains(w, SkillKeys));
        Assert.Equal(new[] { "raised-by-belief" }, backgrounds.Where(b => !b.Properties.ContainsKey("skills")).Select(b => b.Id));

        // Lore: every background has a subject (31 a plain subject or two, 9 a phrase that says what the player chooses).
        Assert.All(backgrounds, b => Assert.False(string.IsNullOrWhiteSpace(b.Properties["lore"] as string), b.Id));
        Assert.Equal(9, backgrounds.Count(b => Regex.IsMatch((string)b.Properties["lore"], "^(related|for the)")));

        // The skill feat: every id (35 different, one background grants one of two by the skill chosen) is a feat of the pack.
        // The field is a list of references to feats (one id, two for the background the skill chosen decides), and no marker of the importer is left in it.
        Assert.All(backgrounds, b => Assert.InRange(Words(b, "skillFeat").Length, 1, 2));
        Assert.Equal(new[] { "martial-disciple" }, backgrounds.Where(b => Words(b, "skillFeat").Length == 2).Select(b => b.Id));
        var granted = backgrounds.SelectMany(b => Words(b, "skillFeat")).ToList();
        Assert.DoesNotContain(granted, id => id.Contains('@') || id.Contains('|'));
        Assert.Equal(41, granted.Count);
        Assert.Equal(35, granted.Distinct().Count());
        Assert.All(granted, id => Assert.Contains(id, feats));

        // The introduction of the section is a rule of its own category.
        var intro = Entries("rule", PackId).Single(r => r.Id == "backgrounds");
        Assert.Equal("Backgrounds", intro.Properties["category"]);
    }

    /// <summary>The price, income, service, formula and cost-of-living tables (and the table of armor materials) are markdown tables inside their rule entries: a header row, a separator and one row to a line, in the book's columns. The Library draws them as tables.</summary>
    [Theory]
    [InlineData("cost-of-living", 4, 4, "3,1,1,1", true)]
    [InlineData("formulas", 4, 11, "2,2,2,2", true)]
    [InlineData("spellcasting-services", 4, 5, "2,1,2,1", true)]
    [InlineData("services", 4, 22, "1,1,1,1", false)]
    [InlineData("animals", 3, 14, "1,4,2", true)]
    [InlineData("income-earned", 6, 22, "2,1,1,1,1,1", false)]
    [InlineData("damaging-armor", 5, 3, "1,1,1,1,1", false)]
    public void ThePriceAndServiceTables_AreMarkdownTables_WithTheirColumnsAndRows(string id, int columns, int rows, string headerWords, bool footnote)
    {
        var rule = Entries("rule", PackId).Single(r => r.Id == id);
        var lines = rule.Description.Split('\n').Select(l => l.Trim()).ToList();
        var table = lines.Where(l => l.StartsWith('|')).ToList();

        Assert.Equal(rows + 2, table.Count); // the header, the separator and the rows
        Assert.All(table, l => Assert.Equal(columns, l.Trim('|').Split('|').Length));
        Assert.Matches(@"^\|( --- \|){" + columns + "}$", table[1]);
        Assert.DoesNotContain(table, l => l.Contains("||"));

        // The header has the book's columns: the number of words in each heading, and none empty.
        Assert.Equal(headerWords, string.Join(',', table[0].Trim('|').Split('|').Select(c => c.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length)));

        // The table is one run of lines (nothing between its rows), and a footnote, where the book prints one, comes after it.
        var first = lines.IndexOf(table[0]);
        Assert.Equal(table, lines.Skip(first).Take(table.Count));
        var note = lines.FindIndex(l => l.StartsWith('*'));
        if (footnote) Assert.True(note > first + table.Count - 1, "the footnote sits after the table");
        else Assert.True(note < 0 || note > first + table.Count - 1);
    }

    /// <summary>The Library's renderer turns one of these tables into an HTML table, with a header row and the rows (an empty cell is a space between bars).</summary>
    [Fact]
    public void ATableOfThePack_IsDrawnAsAnHtmlTable()
    {
        var html = Codex.Rules.TextFormatting.ToHtml(Entries("rule", PackId).Single(r => r.Id == "services").Description);

        Assert.Contains("<table", html);
        Assert.Equal(4, System.Text.RegularExpressions.Regex.Matches(html, "<th scope").Count);
        Assert.Equal(22, System.Text.RegularExpressions.Regex.Matches(html, "<tr").Count - 1);
    }

    /// <summary>
    /// The languages (chapter 7b and leftovers batch 3): the section's own rules and the sign language are rules of the category Languages; the section's two tables list 24 languages (11 common, 13 uncommon), and only the
    /// 9 plainly generic ones ship as `language` entries (named after an ancestry or a generic kind of creature). The 15 others are dropped by redaction rows that hold the hash of the id, and no kept language is one of them
    /// (checked by hash: no name of a dropped language is in this file). The regional languages are not taken.
    /// </summary>
    [Fact]
    public void TheLanguagesAreRulesOfTheirCategory_AndTheNineLanguagesAreThePinnedOnes()
    {
        var rules = Entries("rule", PackId).Where(r => (string)r.Properties["category"] == "Languages").Select(r => r.Id).Order().ToList();
        Assert.Equal(new[] { "languages", "sign-language-rule" }, rules);

        var languages = Entries("language", PackId).ToList();
        Assert.Equal(9, languages.Count);
        Assert.Equal(new[] { "common", "draconic", "dwarven", "elven", "fey-language", "gnomish", "goblin-language", "halfling-language", "orcish" }, languages.Select(l => l.Id).Order(StringComparer.Ordinal));
        Assert.Equal(new[] { "Common", "Draconic", "Dwarven", "Elven", "Fey", "Gnomish", "Goblin", "Halfling", "Orcish" }, languages.Select(l => l.Name).Order(StringComparer.Ordinal));
        Assert.All(languages, l => Assert.Equal("common", (string)l.Properties["rarity"]));
        Assert.All(languages, l => Assert.StartsWith("**Speakers.** ", l.Description));

        // The dropped languages: the hash of each id is in the redaction table (15 rows), still on the denylist, and the id of no kept language.
        var dropped = RedactionTable.Embedded().Rows.Where(r => r.Book == "pc" && r.Action == RedactionRow.DropEntry && r.EntryHash != null && r.Reason.StartsWith("The language's name", StringComparison.Ordinal)).Select(r => r.EntryHash!).ToList();
        Assert.Equal(15, dropped.Count);
        Assert.Equal(15, dropped.Distinct().Count());
        var deny = Denylist.Embedded();
        Assert.All(dropped, h => Assert.True(deny.Contains(h), "a dropped language's name is on the denylist"));
        Assert.All(languages, l => Assert.DoesNotContain(SpanText.Sha256(l.Id), dropped));
        Assert.All(languages, l => Assert.DoesNotContain(Denylist.Hash(l.Name), dropped));

        // The reference to the type: the sheet's Chosen languages is a list of language entries, and the type is in the system under its folder.
        var field = _system.ActorFields.Single(f => f.Key == "chosenLanguages");
        Assert.Equal(FieldType.EntityReference, field.Type);
        Assert.Equal("language", field.TargetEntityType);
        Assert.True(field.Multiple);
        Assert.Equal("languages", _system.EntityTypes.Single(t => t.Type == "language").Folder);

        // The tables of language names are not text of any rule: no run of four capitalized words in a row (a table's rows) in the rules of the section.
        Assert.All(Entries("rule", PackId).Where(r => rules.Contains(r.Id)), r => Assert.DoesNotMatch(@"(?:\b[A-Z][a-z]+\b ){4}", r.Description));
    }

    [Fact]
    public void EveryActionCarriesItsProficiency_AndItsSkillOrNone_AndTheCountsAreThePinnedOnes()
    {
        // The 50 actions of chapter 4; the basic actions and the exploration activities of chapter 9 have their own test (they have no skill and take every action cost).
        var actions = Entries("action", PackId).Where(a => a.Source!.StartsWith("pc > Chapter 4", StringComparison.Ordinal)).ToList();
        var traitKeys = Entries("trait", PackId).Select(e => e.Id).ToHashSet();
        var skillKeys = _system.SheetRules!.Skills!.List.Select(s => s.Key).ToHashSet();

        Assert.All(actions, a =>
        {
            Assert.Contains((string)a.Properties["proficiency"], new[] { "untrained", "trained" });
            if (a.Properties.TryGetValue("skill", out var skill)) Assert.Contains((string)skill, skillKeys); // `lore` is a dropdown option but has no action here: Lore's own prose is a rule
            if (a.Properties.TryGetValue("actions", out var cost)) Assert.Contains((string)cost, new[] { "one", "two" });
            foreach (var key in new[] { "frequency", "trigger", "requirements" })
            {
                if (a.Properties.TryGetValue(key, out var text)) Assert.False(string.IsNullOrWhiteSpace(text as string), $"{a.Id} {key}");
            }

            Assert.False(a.Properties.ContainsKey("category"), a.Id);
            var traits = a.Properties.TryGetValue("traits", out var t) ? Assert.IsAssignableFrom<IEnumerable<object>>(t).Select(x => (string)x).ToList() : new List<string>();
            Assert.All(traits, key => Assert.Contains(key, traitKeys)); // every trait key of an action is a shipped trait
        });

        // Counted from the document: 6 general skill actions (no skill) and 44 in the 17 skills' sections; the overview table lists the same 50 (name, proficiency) pairs.
        var bySkill = actions.GroupBy(a => a.Properties.TryGetValue("skill", out var s) ? (string)s : "").ToDictionary(g => g.Key, g => g.Count());
        Assert.Equal(new Dictionary<string, int>
        {
            [""] = 6, ["acrobatics"] = 4, ["arcana"] = 1, ["athletics"] = 10, ["crafting"] = 3, ["deception"] = 4, ["diplomacy"] = 3, ["intimidation"] = 2,
            ["medicine"] = 4, ["nature"] = 1, ["performance"] = 1, ["society"] = 1, ["stealth"] = 3, ["survival"] = 3, ["thievery"] = 4,
        }, bySkill);
        Assert.Equal(new[] { 31, 19 }, new[] { "untrained", "trained" }.Select(p => actions.Count(a => (string)a.Properties["proficiency"] == p)));

        // The general ones: Recall Knowledge and Subsist are untrained, the other four trained. A skill with no action of its own (Lore, Occultism, Religion) has none.
        var general = actions.Where(a => !a.Properties.ContainsKey("skill")).ToList();
        Assert.Equal(new[] { "recall-knowledge", "subsist" }, general.Where(a => (string)a.Properties["proficiency"] == "untrained").Select(a => a.Id).Order());
        Assert.Equal(4, general.Count(a => (string)a.Properties["proficiency"] == "trained"));
        Assert.DoesNotContain(actions, a => a.Properties.TryGetValue("skill", out var s) && ((string)s is "lore" or "occultism" or "religion"));

        // 24 cost one action, 5 two; the other 21 have no icon (activities of exploration and downtime, and others that take no set number of actions). 18 print a requirements line.
        Assert.Equal(new[] { 24, 5, 21 }, new[] { "one", "two", null }.Select(c => actions.Count(a => (a.Properties.TryGetValue("actions", out var v) ? (string)v : null) == c)));
        Assert.Equal(18, actions.Count(a => a.Properties.ContainsKey("requirements")));

        // Degrees of success: 145 sections in the 50 actions, as many as the bold degree labels at line starts in the document (the importer counts them and fails on a
        // difference, which is how an action that lost its degrees to a sidebar would show). Every degree keeps its position: none follows text of another kind.
        var degrees = actions.Sum(a => a.Description!.Split('\n').Count(l => Regex.IsMatch(l, @"^\*\*(Critical Failure|Critical Success|Failure|Success)\.\*\*")));
        Assert.Equal(145, degrees);

        // No action id repeats another entry's, and none needed the suffix (no name of an action is a feat's, a condition's or a rule's).
        Assert.DoesNotContain(actions, a => a.Id.EndsWith("-action", StringComparison.Ordinal));
    }

    [Fact]
    public void EveryDieASpellRolls_StandsInItsText_AndTheCountsAreThePinnedOnes()
    {
        var spells = Entries("spell", PackId).Where(s => Codex.Rules.YamlValues.Normalize(s.Properties.GetValueOrDefault("use")) is IDictionary<string, object> use && use.Keys.Any(k => k != "conditions")).ToList();
        Assert.Equal(new[] { ("cantrip", 11), ("focus", 24), ("spell", 67) }, spells.GroupBy(s => (string)s.Properties["kind"]).Select(g => (g.Key, g.Count())).OrderBy(g => g.Key));

        // The rows written by hand, each of a spell the pack has, are held against its text by the importer itself.
        Assert.Empty(SpellRollRows.Ids.Except(spells.Select(s => s.Id)));
        Assert.All(spells.Where(s => SpellRollRows.Ids.Contains(s.Id)), s => Assert.NotNull(SpellRollRows.Of(s.Id, s.Description!)));

        Assert.All(spells.Where(s => !SpellRollRows.Ids.Contains(s.Id)), s =>
        {
            var use = Assert.IsAssignableFrom<IDictionary<string, object>>(Codex.Rules.YamlValues.Normalize(s.Properties["use"]));
            // Dice that name their types are printed one by one: "1d12 electricity damage and 1d4 sonic damage".
            Assert.All(((string)use["damage"]).Split('+').Where(part => part.EndsWith(']')), part => Assert.Contains(part.Replace("[", " ").Replace("]", " damage"), s.Description));
            if (!((string)use["damage"]).Contains('[')) Assert.Contains((string)use["damage"], s.Description);
            if (use.TryGetValue("damageType", out var type)) Assert.Contains($"{use["damage"]} {type} damage", s.Description);
            // The step of a spell that fires one more missile is its own dice again, which the text says in words.
            if (use.TryGetValue("perSlot", out var step)) Assert.All(((string)step).Contains('[') ? ((string)step).Split('+') : new[] { (string)step }, part => Assert.Contains(part.Split('[')[0], s.Description));
            Assert.Equal(use.TryGetValue("slotStep", out var every) ? $"{every}" : "1", use.ContainsKey("perSlot") ? System.Text.RegularExpressions.Regex.Match(s.Description!, @"Heightened \(\+(\d+)\)").Groups[1].Value : "1");
        });
    }

    [Fact]
    public void EverySpellCarriesItsKindRankAndTraditions_AndTheCountsAreThePinnedOnes()
    {
        // The spells of the four lists; the focus spells and the rituals are pinned below.
        var spells = Entries("spell", PackId).Where(s => s.Source == "pc > Chapter 7: Spells > Spell Lists > Spells").ToList();
        var traitKeys = Entries("trait", PackId).Select(e => e.Id).ToHashSet();
        var texts = new[] { "castTime", "cost", "range", "area", "targets", "defense", "duration", "trigger", "requirements" };
        var tradition = new[] { "arcane", "divine", "occult", "primal" };

        Assert.All(spells, s =>
        {
            Assert.Contains((string)s.Properties["kind"], new[] { "spell", "cantrip" }); // the focus and ritual kinds are the other two rows'
            Assert.True(s.Properties["rank"] is long and >= 1 and <= 10, s.Id);
            if (s.Properties.TryGetValue("actions", out var cost)) Assert.Contains((string)cost, new[] { "one", "two", "three", "reaction", "free" });
            var traits = Assert.IsAssignableFrom<IEnumerable<object>>(s.Properties["traits"]).Select(t => (string)t).ToList();
            Assert.NotEmpty(traits);
            Assert.All(traits, t => Assert.Matches("^[a-z]+$", t));
            var traditions = Assert.IsAssignableFrom<IEnumerable<object>>(s.Properties["traditions"]).Select(t => (string)t).ToList();
            Assert.NotEmpty(traditions);
            Assert.All(traditions, t => Assert.Contains(t, tradition));
            foreach (var key in texts)
            {
                if (s.Properties.TryGetValue(key, out var text)) Assert.False(string.IsNullOrWhiteSpace(text as string), $"{s.Id} {key}");
            }

            // A cantrip says Cantrip in its header and has the cantrip trait; a spell with no action icon takes minutes or hours, or a range of actions, and says so as its cast time.
            Assert.Equal((string)s.Properties["kind"] == "cantrip", traits.Contains("cantrip"));
            Assert.Equal(!s.Properties.ContainsKey("actions"), s.Properties.ContainsKey("castTime"));
            Assert.False(s.Properties.ContainsKey("category"), s.Id);
            Assert.Equal("pc > Chapter 7: Spells > Spell Lists > Spells", s.Source);
        });

        // Counted from the document: 325 headers (300 spells and 25 cantrips) with one dropped; every cantrip is printed as cantrip 1, its rank when it is cast is half the caster's level.
        Assert.Equal(new[] { 299, 25 }, new[] { "spell", "cantrip" }.Select(k => spells.Count(s => (string)s.Properties["kind"] == k)));
        Assert.Equal(new[] { 58, 55, 34, 33, 39, 24, 20, 15, 12, 9 }, Enumerable.Range(1, 10).Select(r => spells.Count(s => (string)s.Properties["kind"] == "spell" && (long)s.Properties["rank"] == r)));
        Assert.All(spells.Where(s => (string)s.Properties["kind"] == "cantrip"), s => Assert.Equal(1L, s.Properties["rank"]));

        // The four lists name 229, 136, 192 and 166 spells at their ranks (the importer compares them with the parsed spells and fails the run on a difference); the divine one lost the dropped spell.
        Assert.Equal(new[] { 229, 135, 192, 166 }, tradition.Select(t => spells.Count(s => ((IEnumerable<object>)s.Properties["traditions"]).Contains(t))));

        // 229 cost two actions, 35 three, 8 one and 4 are reactions; the other 48 have no icon: 42 take minutes or hours and 6 take one to three actions or two to three.
        Assert.Equal(new[] { 8, 229, 35, 4, 0, 48 }, new[] { "one", "two", "three", "reaction", "free" }.Select(c => spells.Count(s => s.Properties.TryGetValue("actions", out var v) && (string)v == c)).Append(spells.Count(s => !s.Properties.ContainsKey("actions"))));
        Assert.Equal(48, spells.Count(s => s.Properties.ContainsKey("castTime")));
        Assert.Equal(6, spells.Count(s => s.Properties.TryGetValue("castTime", out var v) && ((string)v).EndsWith(" actions", StringComparison.Ordinal)));
        Assert.Equal(new[] { 254, 67, 173, 116, 226, 4, 3, 2 }, new[] { "range", "area", "targets", "defense", "duration", "trigger", "requirements", "cost" }.Select(k => spells.Count(s => s.Properties.ContainsKey(k))));

        // 339 degree sections and 265 heightened entries in the 324 spells (the importer counts the bold labels at line starts in the document and fails on a difference), each its own
        // labelled line in its source order with the text, and a spell's own heightened entries come after its degrees.
        Assert.Equal(339, spells.Sum(s => s.Description!.Split('\n').Count(l => Regex.IsMatch(l, @"^\*\*(Critical Failure|Critical Success|Failure|Success)\.\*\*"))));
        Assert.Equal(265, spells.Sum(s => s.Description!.Split('\n').Count(l => l.StartsWith("**Heightened", StringComparison.Ordinal))));
        Assert.All(spells, s =>
        {
            var lines = s.Description!.Split('\n');
            var firstHeightened = Array.FindIndex(lines, l => l.StartsWith("**Heightened", StringComparison.Ordinal));
            if (firstHeightened >= 0) Assert.DoesNotContain(lines.Skip(firstHeightened), l => Regex.IsMatch(l, @"^\*\*(Critical Failure|Critical Success|Failure|Success)\.\*\*"));
        });

        // A trait line names shipped traits, except four words the entries have no trait for (the rarity word, two luck traits and the summon trait, whose definition is a rule: the box of the summon trait).
        Assert.Equal(new[] { "fortune", "misfortune", "summon", "uncommon" },
            spells.SelectMany(s => ((IEnumerable<object>)s.Properties["traits"]).Select(t => (string)t)).Where(t => !traitKeys.Contains(t)).Distinct().Order());

        // Six spells are named like a trait (darkness, fear, light, possession, scrying, sleep), so they take the suffix, and nothing else does.
        Assert.Equal(new[] { "darkness-spell", "fear-spell", "light-spell", "possession-spell", "scrying-spell", "sleep-spell" }, spells.Where(s => s.Id.EndsWith("-spell", StringComparison.Ordinal)).Select(s => s.Id).Order());
        Assert.DoesNotContain(spells, s => s.Id == "avatar"); // dropped: its mechanic is a list named for the setting's deities
    }

    [Fact]
    public void EveryFocusSpellCarriesItsKindRankAndGroup_AndTheCountsAreThePinnedOnes()
    {
        var focus = Entries("spell", PackId).Where(s => s.Source == "pc > Chapter 7: Spells > Spell Lists > Focus Spells").ToList();
        var traitKeys = Entries("trait", PackId).Select(e => e.Id).ToHashSet();
        var classes = new[] { "bard", "cleric", "druid", "ranger", "witch", "wizard" };

        Assert.All(focus, s =>
        {
            Assert.Contains((string)s.Properties["kind"], new[] { "focus", "cantrip" });
            Assert.True(s.Properties["rank"] is long and >= 1 and <= 10, s.Id);
            if (s.Properties.TryGetValue("actions", out var cost)) Assert.Contains((string)cost, new[] { "one", "two", "three", "reaction", "free" });
            var traits = Assert.IsAssignableFrom<IEnumerable<object>>(s.Properties["traits"]).Select(t => (string)t).ToList();
            Assert.Contains("uncommon", traits);
            Assert.All(traits, t => Assert.Matches("^[a-z]+$", t));
            Assert.Single(traits.Intersect(classes)); // each belongs to one class
            Assert.False(string.IsNullOrWhiteSpace(s.Properties["focusGroup"] as string), s.Id);
            Assert.False(s.Properties.ContainsKey("traditions"), s.Id); // no tradition lists them
            Assert.False(s.Properties.ContainsKey("category"), s.Id);

            // A focus cantrip says Cantrip in its header and has the cantrip trait; every focus spell has the focus trait. A spell with no action icon says its range of costs as its cast time.
            Assert.Equal((string)s.Properties["kind"] == "cantrip", traits.Contains("cantrip"));
            Assert.Equal((string)s.Properties["kind"] == "focus", traits.Contains("focus"));
            Assert.Equal(!s.Properties.ContainsKey("actions"), s.Properties.ContainsKey("castTime"));
        });

        // Counted from the document: 147 headers, 131 of them focus spells and 16 focus cantrips. A cantrip's printed number is its rank here too (the book prints several).
        Assert.Equal(new[] { 131, 16 }, new[] { "focus", "cantrip" }.Select(k => focus.Count(s => (string)s.Properties["kind"] == k)));
        Assert.Equal(new[] { 64, 4, 5, 46, 6, 1, 1, 1, 1, 2 }, Enumerable.Range(1, 10).Select(r => focus.Count(s => (string)s.Properties["kind"] == "focus" && (long)s.Properties["rank"] == r)));
        Assert.Equal(new[] { 10, 2, 2, 0, 1, 0, 1 }, Enumerable.Range(1, 7).Select(r => focus.Count(s => (string)s.Properties["kind"] == "cantrip" && (long)s.Properties["rank"] == r)));

        // By class (the class trait of the trait line) and by group (the heading the book sets each under): 59 headings, 3 of them hold no spell of their own (a class's heading above its groups).
        Assert.Equal(new[] { 19, 74, 9, 11, 20, 14 }, classes.Select(c => focus.Count(s => ((IEnumerable<object>)s.Properties["traits"]).Contains(c))));
        var groups = focus.GroupBy(s => (string)s.Properties["focusGroup"]).ToDictionary(g => g.Key, g => g.Count());
        Assert.Equal(56, groups.Count);
        Assert.Equal(new[] { 19, 1, 13, 7 }, new[] { "Bard Composition Spells", "Druid Order Spells", "Witch Hex Spells", "Patron Hex Cantrips" }.Select(g => groups[g]));
        Assert.Equal(new[] { 3, 4, 2, 2 }, new[] { "Initiate Warden Spells", "Advanced Warden Spells", "Master Warden Spells", "Peerless Warden Spells" }.Select(g => groups[g]));
        Assert.Equal(new[] { 1, 2, 3, 2 }, new[] { "Animal Order", "Leaf Order", "Storm Order", "Untamed Order" }.Select(g => groups[g]));
        // 37 domains of a cleric, two spells each (a rank 1 and a rank 4); the 7 schools of a wizard have two each.
        var domains = focus.Where(s => ((IEnumerable<object>)s.Properties["traits"]).Contains("cleric")).GroupBy(s => (string)s.Properties["focusGroup"]).ToList();
        Assert.Equal(37, domains.Count);
        Assert.All(domains, d => Assert.Equal(new long[] { 1, 4 }, d.Select(s => (long)s.Properties["rank"]).Order()));
        Assert.Equal(7, focus.Where(s => ((IEnumerable<object>)s.Properties["traits"]).Contains("wizard")).Select(s => (string)s.Properties["focusGroup"]).Distinct().Count());

        // 62 take one action, 51 two, 1 three, 21 are reactions and 7 are free; the other 5 have no icon and a range of costs (to or or) as their cast time.
        Assert.Equal(new[] { 62, 51, 1, 21, 7, 5 }, new[] { "one", "two", "three", "reaction", "free" }.Select(c => focus.Count(s => s.Properties.TryGetValue("actions", out var v) && (string)v == c)).Append(focus.Count(s => !s.Properties.ContainsKey("actions"))));
        Assert.Equal(new[] { "1 or 2 actions", "1 to 2 actions", "1 to 2 actions", "1 to 3 actions", "1 to 3 actions" }, focus.Where(s => s.Properties.ContainsKey("castTime")).Select(s => (string)s.Properties["castTime"]).Order());
        Assert.Equal(new[] { 87, 27, 77, 39, 92, 24, 3, 0 }, new[] { "range", "area", "targets", "defense", "duration", "trigger", "requirements", "cost" }.Select(k => focus.Count(s => s.Properties.ContainsKey(k))));

        // 101 degree sections and 73 heightened entries in the 147 (the importer counts the bold labels at line starts in the document, with the other spells', and fails on a difference).
        Assert.Equal(101, focus.Sum(s => s.Description!.Split('\n').Count(l => Regex.IsMatch(l, @"^\*\*(Critical Failure|Critical Success|Failure|Success)\.\*\*"))));
        Assert.Equal(73, focus.Sum(s => s.Description!.Split('\n').Count(l => l.StartsWith("**Heightened", StringComparison.Ordinal))));

        // The trait lines name shipped traits, except two words the entries have no trait for (the luck trait and the rarity word).
        Assert.Equal(new[] { "fortune", "uncommon" },
            focus.SelectMany(s => ((IEnumerable<object>)s.Properties["traits"]).Select(t => (string)t)).Where(t => !traitKeys.Contains(t)).Distinct().Order());

        // The patron each hex cantrip names is the setting's: its line is cut, and so is every deity and place a spell's example named (see the redaction rows).
        Assert.DoesNotContain(focus, s => s.Description!.Contains("**Patron.**", StringComparison.Ordinal));
        Assert.Contains("**Lesson.**", focus.Single(s => s.Id == "curse-of-death").Description);
        Assert.Contains("**Muse.**", focus.Single(s => s.Id == "fortissimo-composition").Description);
    }

    [Fact]
    public void EveryRitualCarriesItsRankChecksAndCasters_AndTheCountsAreThePinnedOnes()
    {
        var rituals = Entries("spell", PackId).Where(s => s.Source == "pc > Chapter 7: Spells > Spell Lists > Rituals > Rituals").ToList();
        var texts = new[] { "castTime", "cost", "requirements", "secondaryCasters", "primaryCheck", "secondaryChecks", "range", "area", "targets", "duration" };

        Assert.Equal(19, rituals.Count);
        Assert.All(rituals, s =>
        {
            Assert.Equal("ritual", s.Properties["kind"]);
            Assert.True(s.Properties["rank"] is long and >= 2 and <= 10, s.Id);
            Assert.False(s.Properties.ContainsKey("actions"), s.Id); // a ritual takes days or hours
            var traits = Assert.IsAssignableFrom<IEnumerable<object>>(s.Properties["traits"]).Select(t => (string)t).ToList();
            Assert.Single(traits.Intersect(new[] { "uncommon", "rare" }));
            Assert.All(traits, t => Assert.Matches("^[a-z]+$", t));
            Assert.False(s.Properties.ContainsKey("traditions"), s.Id);
            Assert.False(s.Properties.ContainsKey("focusGroup"), s.Id);
            Assert.False(s.Properties.ContainsKey("category"), s.Id);
            // The three labelled lines only a ritual prints, and its casting time, are always there.
            foreach (var key in new[] { "castTime", "secondaryCasters", "primaryCheck", "secondaryChecks" }) Assert.True(s.Properties.ContainsKey(key), $"{s.Id} {key}");
            // (A count of one or two secondary casters is a number to the loader: the value is read by its text.)
            foreach (var key in texts) if (s.Properties.TryGetValue(key, out var text)) Assert.False(string.IsNullOrWhiteSpace(Convert.ToString(text, System.Globalization.CultureInfo.InvariantCulture)), $"{s.Id} {key}");
            // The second and third labels of a stat line are cut at the semicolon before them.
            Assert.All(texts.Where(k => s.Properties.ContainsKey(k)), k => Assert.DoesNotMatch("; (Secondary|Primary)", Convert.ToString(s.Properties[k], System.Globalization.CultureInfo.InvariantCulture)!));
        });

        // The book lists the rituals by rank (the importer compares the list with the entries, as sets of (name, rank), and fails on a difference): 3, 2, 3, 3, 4, 2, 1 and 1 of ranks 2 to 8 and 10.
        Assert.Equal(new[] { 3, 2, 3, 3, 4, 2, 1, 0, 1 }, new[] { 2, 3, 4, 5, 6, 7, 8, 9, 10 }.Select(r => rituals.Count(s => (long)s.Properties["rank"] == r)));
        Assert.Equal(18, rituals.Count(s => ((IEnumerable<object>)s.Properties["traits"]).Contains("uncommon")));
        Assert.Equal(new[] { "rare", "uncommon" }, rituals.SelectMany(s => ((IEnumerable<object>)s.Properties["traits"]).Select(t => (string)t)).Where(t => t is "rare" or "uncommon").Distinct().Order());
        Assert.Equal(new[] { 19, 15, 1, 12, 5, 10, 10 }, new[] { "castTime", "cost", "requirements", "range", "area", "targets", "duration" }.Select(k => rituals.Count(s => s.Properties.ContainsKey(k))));
        Assert.Equal(72, rituals.Sum(s => s.Description!.Split('\n').Count(l => Regex.IsMatch(l, @"^\*\*(Critical Failure|Critical Success|Failure|Success)\.\*\*"))));
        Assert.Equal(11, rituals.Sum(s => s.Description!.Split('\n').Count(l => l.StartsWith("**Heightened", StringComparison.Ordinal))));

        // The sentences of three rituals that named a deity, the realm of the dead or a plane of the setting are replaced (the denylist gate checks that no such name is left).
        Assert.Contains("beyond death", rituals.Single(s => s.Id == "resurrect").Description);
        Assert.DoesNotContain("(such as", rituals.Single(s => s.Id == "consecrate").Description, StringComparison.Ordinal); // no parenthetical example is left in the replaced sentence
        // The older label of a saving throw is the defense field (two focus spells print it), and the option lines of a spell that takes one or two actions are paragraphs of their own.
        Assert.All(new[] { "pied-piping", "waking-nightmare" }, id => Assert.Equal("Will", Entries("spell", PackId).Single(s => s.Id == id).Properties["defense"]));
        Assert.DoesNotContain(Entries("spell", PackId), s => s.Description!.Contains("**Saving Throw.**", StringComparison.Ordinal));
        Assert.Contains("\n[1 action] (manipulate) The spell has a range of touch.", "\n" + Entries("spell", PackId).Single(s => s.Id == "heal-companion").Description);
    }

    [Fact]
    public void TheSpellcastingRules_AreRulesOfTheCategorySpells_AndTheTwoBoxesAreTheOnlyOnesAmongTheSpells()
    {
        var casting = Entries("rule", PackId).Where(r => (string)r.Properties["category"] == "Spells").ToList();
        var rules = casting.Where(r => !r.Source!.Contains("Rituals", StringComparison.Ordinal)).ToList();

        // The rules of casting a ritual: the section's own text, its five children (the secondary checks are a paragraph of the checks) and the box of costs by creature level among the rituals.
        Assert.Equal(new[] { "casting-rituals", "checks", "cost", "creature-creation-rituals", "effect", "learning-rituals", "secondary-casters" }, casting.Except(rules).Select(r => r.Id).Order());
        Assert.Equal("pc > Chapter 7: Spells > Spell Lists > Rituals > Casting Rituals", casting.Single(r => r.Id == "casting-rituals").Source);
        Assert.Equal("pc > Chapter 7: Spells > Spell Lists > Rituals > Rituals", casting.Single(r => r.Id == "creature-creation-rituals").Source);
        Assert.Contains("Secondary Checks", casting.Single(r => r.Id == "checks").Description);
        Assert.Equal(46, casting.Count); // 4 of them boxes (leftovers batch 1): darkness and light, illusions, the spellshape actions and the subtle spells

        Assert.Equal(39, rules.Count);
        Assert.Contains(rules, r => r.Id == "spellcasting" && r.Source == "pc > Chapter 7: Spells");
        Assert.Contains(rules, r => r.Id == "prepared-spells" && r.Source == "pc > Chapter 7: Spells > Spell Slots > Prepared Spells");
        Assert.Equal(new[] { "phantasmal-minion-statistics", "the-summon-trait" }, rules.Where(r => r.Source == "pc > Chapter 7: Spells > Spell Lists > Spells").Select(r => r.Id).Order());

        // The sections that have child sections are an entry of their own text and an entry for each child: 15 sections, 17 children, the chapter's introduction and the 2 boxes.
        Assert.Equal(1 + 15 + 17 + 2 + 4, rules.Count);
        Assert.Equal(15, rules.Count(r => r.Source!.Split(" > ").Length == 3));
        Assert.Equal(17 + 2, rules.Count(r => r.Source!.Split(" > ").Length == 4 && !r.Source.Contains("Spell Lists", StringComparison.Ordinal)));

        // The heightened and the unlabelled stat line of a spell example are rules text, so the example of how a spell is set out keeps its labels as bold run-in headings.
        Assert.Contains("**Tradition.**", rules.Single(r => r.Id == "reading-spells").Description);
        Assert.Contains("**Heightened (rank).**", rules.Single(r => r.Id == "reading-spells").Description);
    }

    [Fact]
    public void EveryArmorShieldAndWeaponCarriesItsStatistics_AndTheCountsAreThePinnedOnes()
    {
        // Chapter 6a, counted from the document two ways (see docs/DEGREES_IMPORT_DESIGN.md, section 17). Armor: 13 rows in the two armor tables, one of them the row for wearing none (no item and no
        // description), against 12 descriptions. Shields: 4 rows and 4 descriptions. Weapons: 84 rows in the weapon tables, one of them the alchemical bomb (whose statistics are the gear chapter's, and whose
        // description is left to it), against 87 descriptions, 4 of them kinds of ammunition (a rule: their prices sit under the weapons that fire them) and the fist's row has none of its own.
        var armor = Entries("armor", PackId).ToList();
        var shields = armor.Where(a => a.Properties.GetValueOrDefault("armorType")?.ToString() == "shield").ToList();
        var body = armor.Except(shields).ToList();
        var weapons = Entries("weapon", PackId).ToList();
        Assert.Equal(16, armor.Count);
        Assert.Equal(12, body.Count);
        Assert.Equal(4, shields.Count);
        Assert.Equal(83, weapons.Count);

        // Body armor: the base armor class is 10 plus the printed bonus, the Dexterity cap and the category of its band.
        Assert.All(body, a =>
        {
            Assert.Equal("pc > Chapter 6: Equipment > Armor > Armor Descriptions", a.Source);
            Assert.True(a.Properties["armorBase"] is long, a.Id);
            Assert.Contains(a.Properties["armorCategory"], new object[] { "unarmored", "light", "medium", "heavy" });
        });
        Assert.Equal(new[] { "heavy:3", "light:4", "medium:4", "unarmored:1" }, body.GroupBy(a => (string)a.Properties["armorCategory"]).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => $"{g.Key}:{g.Count()}"));
        Assert.Equal(new[] { "chain:2", "cloth:2", "composite:2", "leather:3", "plate:3" }, body.GroupBy(a => (string)a.Properties["group"]).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => $"{g.Key}:{g.Count()}"));
        Assert.Equal(new[]
        {
            "breastplate 14 1", "chain-mail 14 1", "chain-shirt 12 3", "explorer-s-clothing 10 5", "full-plate 16 0", "half-plate 15 1",
            "hide-armor 13 2", "leather 11 4", "padded-armor 11 3", "scale-mail 13 2", "splint-mail 15 1", "studded-leather 12 3",
        }, body.OrderBy(a => a.Id, StringComparer.Ordinal).Select(a => $"{a.Id} {a.Properties["armorBase"]} {a.Properties["armorDexCap"]}"));
        // The suits and the weapons whose name the book prints with an item level.
        Assert.Equal(new[] { "composite-longbow 1", "composite-shortbow 1", "full-plate 2", "half-plate 1", "splint-mail 1" },
            armor.Concat(weapons).Where(e => e.Properties.ContainsKey("level")).OrderBy(e => e.Id, StringComparer.Ordinal).Select(e => $"{e.Id} {e.Properties["level"]}"));
        // Four of the armor groups' traits are the armor traits: bulwark, comfort, flexible and noisy.
        Assert.Equal(new[] { "bulwark", "comfort", "flexible", "noisy" }, body.SelectMany(a => ((IEnumerable<object>?)a.Properties.GetValueOrDefault("traits") ?? Array.Empty<object>()).Select(t => (string)t)).Distinct().Order());

        // Shields: armorType shield with the bonus, hardness, hit points and broken threshold; no base armor class and no category.
        Assert.All(shields, s =>
        {
            Assert.Equal("pc > Chapter 6: Equipment > Shields > Shield Descriptions", s.Source);
            Assert.False(s.Properties.ContainsKey("armorBase"), s.Id);
            Assert.False(s.Properties.ContainsKey("armorCategory"), s.Id);
        });
        Assert.Equal(new[] { "buckler 1 3 6 3", "steel-shield 2 5 20 10", "tower-shield 2 5 20 10", "wooden-shield 2 3 12 6" },
            shields.OrderBy(s => s.Id, StringComparer.Ordinal).Select(s => $"{s.Id} {s.Properties["armorClassBonus"]} {s.Properties["hardness"]} {s.Properties["hp"]} {s.Properties["brokenThreshold"]}"));

        // Weapons: the categories (the advanced one is new), melee and ranged, the groups, the hands, the reload of the ranged ones, the damage dice and types.
        Assert.All(weapons, w =>
        {
            Assert.Equal("pc > Chapter 6: Equipment > Weapons > Weapon Descriptions", w.Source);
            Assert.Contains("weapons", w.Tags);
            Assert.True(w.Properties["use"] is IDictionary<string, object>, w.Id);
            Assert.Equal(w.Properties["damage"]?.ToString(), ((IDictionary<string, object>)w.Properties["use"])["damage"]?.ToString());
        });
        string Counts(IEnumerable<string> keys) => string.Join(' ', keys.GroupBy(k => k).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => $"{g.Key}:{g.Count()}"));
        Assert.Equal("advanced:4 martial:58 simple:20 unarmed:1", Counts(weapons.Select(w => (string)w.Properties["weaponCategory"])));
        Assert.Equal(15, weapons.Count(w => w.Properties.ContainsKey("range")));
        Assert.Equal(68, weapons.Count(w => !w.Properties.ContainsKey("range")));
        Assert.Equal("melee:68 ranged:15", Counts(weapons.Select(w => ((IDictionary<string, object>)w.Properties["use"])["attack"]!.ToString()!)));
        Assert.Equal("axe:5 bow:4 brawling:3 club:10 crossbow:4 dart:4 flail:5 hammer:4 knife:10 pick:3 polearm:6 shield:3 sling:3 spear:5 sword:14", Counts(weapons.Select(w => (string)w.Properties["group"])));
        Assert.Equal("1:57 1+:4 2:22", Counts(weapons.Select(w => w.Properties["hands"]!.ToString()!)));
        Assert.Equal("0:5 1:6 2:1 none:3", Counts(weapons.Where(w => w.Properties.ContainsKey("range")).Select(w => w.Properties.TryGetValue("reload", out var r) ? r!.ToString()! : "none"))); // none: the thrown weapons, drawn rather than reloaded
        Assert.Equal("1:1 1d10:11 1d12:3 1d4:19 1d6:31 1d8:18", Counts(weapons.Select(w => w.Properties["damage"]!.ToString()!)));
        Assert.Equal("bludgeoning:24 piercing:34 slashing:25", Counts(weapons.Select(w => (string)w.Properties["damageType"])));
        Assert.Equal(11, weapons.Count(w => w.Properties.ContainsKey("ammunition")));
        IEnumerable<object> TraitsOf(ContentEntry e) => (IEnumerable<object>?)e.Properties.GetValueOrDefault("traits") ?? Array.Empty<object>();
        Assert.Equal(19, weapons.Count(w => TraitsOf(w).Contains("finesse")));
        Assert.Equal(23, weapons.Count(w => TraitsOf(w).Contains("uncommon"))); // the rows under a rarity heading
        Assert.Equal("simple", weapons.Single(w => w.Id == "dagger").Properties["weaponCategory"]);
        // A finesse weapon may use Dexterity, a ranged one uses Dexterity and the rest use Strength (the book's attack rolls, Weapons > Attack Rolls).
        Assert.All(weapons, w =>
        {
            var use = (IDictionary<string, object>)w.Properties["use"];
            var finesse = TraitsOf(w).Contains("finesse");
            var expected = use["attack"]?.ToString() == "ranged" ? "dex" : finesse ? "str,dex" : "str";
            Assert.Equal(expected, string.Join(',', ((IEnumerable<object>)use["abilities"]).Select(a => a.ToString())));
        });

        // The traits of the table rows: six are the ancestries' (shipped as traits), the others have their definitions in the rule of the weapon traits and the armor statistics, one is the rarity.
        var shippedTraits = Entries("trait", PackId).Select(t => t.Id).ToHashSet();
        var keys = armor.Concat(weapons).SelectMany(e => ((IEnumerable<object>?)e.Properties.GetValueOrDefault("traits") ?? Array.Empty<object>()).Select(t => (string)t)).Distinct().Order().ToList();
        Assert.Equal(38, keys.Count);
        // Since leftovers batch 1 the weapon traits (24) and the armor traits (4) have trait entries too, made from their definitions in the two rules (which stay); disarm, shove and trip have none, as an action of the same name has the id.
        var withEntry = new[] { "agile", "attached", "backstabber", "backswing", "bulwark", "comfort", "concealable", "deadly", "dwarf", "elf", "fatal", "finesse", "flexible", "forceful", "free-hand", "gnome", "goblin", "halfling", "jousting", "nonlethal", "noisy", "orc", "parry", "propulsive", "ranged-trip", "reach", "sweep", "thrown", "twin", "two-hand", "unarmed", "versatile", "volley" };
        Assert.Equal(withEntry.Order(), keys.Where(shippedTraits.Contains));
        Assert.Equal(new[] { "disarm", "monk", "shove", "trip", "uncommon" }, keys.Where(k => !shippedTraits.Contains(k))); // the monk's definition says only who learns the weapons, so it is no trait (it stays in the rule)
        var definitions = Entries("rule", PackId).Where(r => r.Id is "weapon-traits" or "armor-statistics").Select(r => r.Description!).ToList();
        Assert.All(keys.Where(k => !shippedTraits.Contains(k) && k != "uncommon"), k =>
            Assert.Contains(definitions, d => Regex.IsMatch(d, "(?im)^" + k.Replace("-", "[- ]") + ":")));

        // The rules sections of the chapter: 38 of the category Equipment from the first half (the armor, shields and weapons, and the one that holds the kinds of ammunition) and 16 from the gear, and the 2 sidebars of the armor (the materials and the damaging of armor: leftovers batch 1) (56 in all).
        var rules = Entries("rule", PackId).Where(r => (string)r.Properties["category"] == "Equipment").ToList();
        Assert.Equal(56, rules.Count);
        Assert.Equal(new[] { "arrow", "blowgun dart", "bolt", "sling bullet" }, new[] { "Arrow", "Blowgun Dart", "Bolt", "Sling Bullet" }.Where(n => rules.Single(r => r.Id == "kinds-of-ammunition").Description!.Contains($"**{n}.**", StringComparison.Ordinal)).Select(n => n.ToLowerInvariant()));
        Assert.Equal(new[] { "armor-statistics", "gear-statistics", "shield-statistics", "weapon-statistics" }, rules.Where(r => r.Id.EndsWith("-statistics", StringComparison.Ordinal)).Select(r => r.Id).Order());
    }

    /// <summary>
    /// Chapter 6b: the gear. 124 rows of the gear tables (the adventuring gear in two panels with its uncommon half, the three alchemical tables, the assistive items and the barding), counted from the document two ways: the rows by
    /// position (124) and the descriptions by their bold names (65: 58 of rows and 7 of the headings the rows sit under), of which 46 rows read a heading's or a row's description, and 20 have none (18 names, two sizes of barding each).
    /// Each is one `gear` entry; 16 `rule` entries of the category Equipment come with them (the section texts, the price tables as text rows, and the one sidebar the take-list names).
    /// </summary>
    [Fact]
    public void EveryGearEntryCarriesItsStatistics_AndTheCountsAreThePinnedOnes()
    {
        var gear = Entries("gear", PackId).ToList();
        Assert.Equal(124, gear.Count);

        // Price, Bulk and hands are Text fields: the loader keeps what the pack prints (a Bulk of "1", a price of "0") as a string, so a number and the letter L are one type.
        string? Text(ContentEntry e, string key) => e.Properties.TryGetValue(key, out var value) ? Assert.IsType<string>(value) : null;
        string Counts(IEnumerable<string?> values) => string.Join(' ', values.GroupBy(v => v ?? "-").OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => $"{g.Key}:{g.Count()}"));
        IEnumerable<string> TraitsOf(ContentEntry e) => ((IEnumerable<object>?)e.Properties.GetValueOrDefault("traits") ?? Array.Empty<object>()).Select(t => (string)t);

        Assert.All(gear, g =>
        {
            Assert.StartsWith("pc > Chapter 6: Equipment > Gear > ", g.Source);
            Assert.False(string.IsNullOrWhiteSpace(Text(g, "price")), g.Id);
            Assert.Contains(Text(g, "kind"), new[] { "gear", "bomb", "elixir", "alchemical-tool", "assistive", "barding" });
            // A gear entry is an item to carry: no weapon `use` map and no `weapons` tag (the sheet's Strike reads one dice expression; a bomb has three kinds of damage).
            Assert.DoesNotContain("weapons", g.Tags);
            Assert.False(g.Properties.ContainsKey("use"), g.Id);
        });

        // By table: the adventuring gear (99 and the 4 of the uncommon half), the assistive items, the barding and the three alchemical tables.
        Assert.Equal("alchemical-tool:3 assistive:9 barding:4 bomb:2 elixir:3 gear:103", Counts(gear.Select(g => Text(g, "kind"))));
        Assert.Equal(new[] { "survey-map", "survey-map-atlas", "scholarly-journal", "scholarly-journal-compendium" }.Order(), gear.Where(g => TraitsOf(g).Contains("uncommon")).Select(g => g.Id).Order());

        // The item levels the tables print (a level in brackets after the name): 37 rows, the others are level 0 by the chapter's own rule.
        Assert.Equal("-:87 0:2 1:3 17:2 2:3 3:24 4:1 9:2", Counts(gear.Select(g => g.Properties.TryGetValue("level", out var l) ? l.ToString() : null)));
        Assert.Equal("-:32 1:33 1 or 2:9 2:48 see text:2", Counts(gear.Select(g => Text(g, "hands"))));
        Assert.Equal("-:38 1:20 12:1 16:2 2:6 3:2 4:2 6:2 8:1 L:50", Counts(gear.Select(g => Text(g, "bulk"))));
        Assert.Equal(49, gear.Count(g => g.Properties.ContainsKey("variantOf"))); // an indented row: a version of the row above it, or a row of a heading
        Assert.Equal("Lock", Text(gear.Single(g => g.Id == "superior-lock"), "variantOf"));
        Assert.Equal("Wheelchair", Text(gear.Single(g => g.Id == "chair-storage"), "variantOf"));
        Assert.Equal("Clothing, Explorer's", gear.Single(g => g.Id == "clothing-explorer-s").Name); // a heading and its row name one entry

        // The alchemical items carry the two traits their table's note says all of them have, and the note.
        var alchemical = gear.Where(g => Text(g, "kind") is "bomb" or "elixir" or "alchemical-tool").ToList();
        Assert.Equal(8, alchemical.Count);
        Assert.All(alchemical, g =>
        {
            Assert.Contains("alchemical", TraitsOf(g));
            Assert.Contains("consumable", TraitsOf(g));
            Assert.Contains("**Note.** All these items", g.Description);
        });
        Assert.Equal(new[] { "acid", "bomb", "splash", "alchemical", "consumable" }, TraitsOf(gear.Single(g => g.Id == "lesser-acid-flask")));

        // The toolkits' hands (1 or 2) carry the note under the table (its page pointer is redacted to a pointer by title).
        Assert.Equal(16, gear.Count(g => g.Description!.Contains("**Note.**", StringComparison.Ordinal)));
        Assert.Equal(8, gear.Count(g => g.Description!.Contains("See Wearing Toolkits for details.", StringComparison.Ordinal)));
        Assert.Equal(9, gear.Count(g => Text(g, "hands") == "1 or 2"));
        Assert.Equal(20, gear.Count(g => g.Description!.TrimStart().StartsWith("**", StringComparison.Ordinal))); // 20 rows have no paragraph: their text is their statistics
        Assert.Equal("barding", Text(gear.Single(g => g.Id == "heavy-barding-small-or-medium"), "kind"));
        Assert.Equal(2, ((long)gear.Single(g => g.Id == "heavy-barding-small-or-medium").Properties["level"]));
        Assert.Contains("**AC Bonus.** +3", gear.Single(g => g.Id == "heavy-barding-large").Description);

        // The gear rules: the sections, the price tables as text rows, and the sidebar the take-list names.
        var rules = Entries("rule", PackId).Where(r => r.Source!.StartsWith("pc > Chapter 6: Equipment > Gear", StringComparison.Ordinal)).ToList();
        Assert.Equal(16, rules.Count);
        Assert.Equal(
            new[] { "alchemical-bombs", "alchemical-gear", "alchemical-tools", "animals", "assistive-items", "barding", "cost-of-living", "elixirs", "formulas", "gear-statistics", "hands", "services", "spellcasting-services", "transportation", "wearing-toolkits", "wheelchair-rules" },
            rules.Select(r => r.Id).Order());
        Assert.All(rules, r => Assert.Equal("Equipment", r.Properties["category"]));
        Assert.Contains("Adjustable Seat Belts: ", rules.Single(r => r.Id == "wheelchair-rules").Description);
        Assert.Equal("pc > Chapter 6: Equipment > Gear > Sidebar: Wheelchair Rules", rules.Single(r => r.Id == "wheelchair-rules").Source); // the bookmark path, prefix and all

        // Each gear entry says the section its table and paragraph are in, not the first section of the row.
        const string Gear = "pc > Chapter 6: Equipment > Gear > ";
        Assert.Equal(new[] { Gear + "Adventuring Gear" }, gear.Where(g => Text(g, "kind") == "gear").Select(g => g.Source!).Distinct());
        Assert.Equal(Gear + "Alchemical Gear > Alchemical Bombs", gear.Single(g => g.Id == "lesser-acid-flask").Source);
        Assert.Equal(Gear + "Alchemical Gear > Elixirs", gear.Single(g => g.Id == "minor-elixir-of-life").Source);
        Assert.Equal(Gear + "Alchemical Gear > Alchemical Tools", gear.Single(g => g.Id == "glow-rod").Source);
        Assert.Equal(new[] { Gear + "Assistive Items" }, gear.Where(g => Text(g, "kind") == "assistive").Select(g => g.Source!).Distinct());
        Assert.Equal(new[] { Gear + "Animals > Barding" }, gear.Where(g => Text(g, "kind") == "barding").Select(g => g.Source!).Distinct());
        Assert.Contains("| Item Level | Formula Price | Item Level | Formula Price |", rules.Single(r => r.Id == "formulas").Description);
        Assert.Contains("| 1st | 3 gp | 6th | 160 gp |", rules.Single(r => r.Id == "spellcasting-services").Description);
        Assert.Contains("| Ship | 6 cp | | |", rules.Single(r => r.Id == "services").Description); // a row named in plain words (its first word is on a redaction row elsewhere)
        Assert.DoesNotContain("Golarion", string.Join(' ', rules.Select(r => r.Description)));
    }

    /// <summary>
    /// The class framework, the fighter and the rogue (chapter 8a). A class's numbers are the statistics box and initial proficiencies the book prints (a choice of two key attributes is written a|b; the rogue's box says
    /// "Dexterity or other", and its subclasses, the rackets, hold the other options), its feature rows are the class features under their own headings (the advancement table agrees with them, which the importer checks:
    /// 24 and 28 rows), and its feats are counted from the document four ways (headers, trait lines, level markers and the printed list of the class's feats; 92 and 81). Each class is named like a shipped trait, so it takes
    /// the suffix of its type; two feats are named like one of the other class's and take their class as a suffix. Every grant to a ranked list names a list and entries the sheet has.
    /// </summary>
    [Fact]
    public void EveryClassCarriesItsStatisticsAndFeatureRows_AndTheCountsAreThePinnedOnes()
    {
        var classes = Entries("class", PackId).Where(c => c.Id is "fighter-class" or "rogue-class").OrderBy(c => c.Id, StringComparer.Ordinal).ToList();
        Assert.Equal(new[] { "fighter-class", "rogue-class" }, classes.Select(c => c.Id));
        Assert.All(classes, c => Assert.Matches(@"^pc > Chapter 3: Classes > (Fighter|Rogue)$", c.Source!));
        Assert.Equal(new long[] { 10, 8 }, classes.Select(c => Convert.ToInt64(c.Properties["hp"])));
        Assert.Equal(new[] { "str|dex", "dex" }, classes.Select(c => (string)c.Properties["keyAttribute"]));
        Assert.Equal(new[] { "str|dex" }, Words(classes[0], "boosts"));
        Assert.Equal(new[] { "dex" }, Words(classes[1], "boosts"));
        Assert.Equal(new[] { "wis" }, Words(classes[0], "savingThrows"));
        Assert.Equal(new[] { "con" }, Words(classes[1], "savingThrows"));
        Assert.Equal(new long[] { 3, 7 }, classes.Select(c => Convert.ToInt64(c.Properties["extraSkills"])));

        // The feature rows: 24 and 28 (the advancement table lists 20 levels for each), at the levels the headings give; each has a name, a level and a text.
        var rows = classes.Select(c => ((IEnumerable<object>)c.Properties["features"]).Cast<IDictionary<string, object>>().ToList()).ToList();
        Assert.Equal(new[] { 24, 28 }, rows.Select(r => r.Count));
        Assert.All(rows.SelectMany(r => r), r =>
        {
            Assert.False(string.IsNullOrWhiteSpace((string)r["name"]));
            Assert.InRange(Convert.ToInt64(r["level"]), 1, 20);
            Assert.False(string.IsNullOrWhiteSpace((string)r["description"]));
            Assert.DoesNotMatch(@"\bpages? \d|Chapter \d", (string)r["description"]);
        });
        Assert.Equal(new[] { 1, 1, 1, 1, 1, 1, 2, 3, 3, 3, 5, 5, 7, 7, 9, 9, 11, 11, 13, 15, 15, 15, 17, 19 }, rows[0].Select(r => (int)Convert.ToInt64(r["level"])));
        Assert.Equal(new[] { 1, 1, 1, 1, 1, 1, 1, 1, 2, 3, 3, 5, 5, 7, 7, 7, 9, 9, 11, 13, 13, 13, 13, 15, 15, 17, 19, 19 }, rows[1].Select(r => (int)Convert.ToInt64(r["level"])));

        // Every grant names a ranked list of the sheet and entries the list has, and a rank of the system's four (a skill grant names a skill of the sheet).
        var lists = _system.SheetRules!.Ranked.ToDictionary(l => l.Key, l => l.Keys().Select(k => k.Key).ToList(), StringComparer.Ordinal);
        var grants = rows.SelectMany(r => r).Concat(Entries("subclass", PackId).Where(s => (string)s.Properties["class"] == "rogue-class").SelectMany(s => ((IEnumerable<object>)s.Properties["features"]).Cast<IDictionary<string, object>>()))
            .Where(r => r.ContainsKey("adds")).SelectMany(r => ((IEnumerable<object>)r["adds"]).Cast<IDictionary<string, object>>()).ToList();
        Assert.NotEmpty(grants);
        Assert.All(grants, g =>
        {
            Assert.Contains((string)g["rank"], new[] { "trained", "expert", "master", "legendary" });
            var to = (string)g["to"];
            var entries = g.TryGetValue("entries", out var e) ? ((IEnumerable<object>)e).Select(x => (string)x).ToList() : new List<string>();
            if (to == "skills") Assert.All(entries, k => Assert.Contains(k, SkillKeys));
            else if (to == "saves") Assert.All(entries, k => Assert.Contains(k, AttributeWords));
            else
            {
                Assert.Contains(to, lists.Keys);
                Assert.All(entries, k => Assert.Contains(k, lists[to]));
            }
        });

        // The rackets (subclasses): four, each naming the rogue; the three that print another key attribute hold it, the thief prints none.
        var rackets = Entries("subclass", PackId).Where(s => (string)s.Properties["class"] == "rogue-class").OrderBy(s => s.Id, StringComparer.Ordinal).ToList();
        Assert.Equal(new[] { "mastermind", "ruffian", "scoundrel", "thief" }, rackets.Select(s => s.Id));
        Assert.All(rackets, s => Assert.Equal("rogue-class", (string)s.Properties["class"]));
        Assert.All(rackets, s => Assert.Equal("pc > Chapter 3: Classes > Rogue > Rogue's Racket", s.Source));
        Assert.Equal(new[] { "int", "str", "cha" }, rackets.Where(s => s.Properties.ContainsKey("keyAttribute")).Select(s => (string)s.Properties["keyAttribute"]));
        Assert.Equal(new[] { 1, 3, 1, 1 }, rackets.Select(s => ((IEnumerable<object>)s.Properties["features"]).Count()));

        // The class feats: 92 and 81, by level (1, 2, 4, ... 20), each carrying its class's key, and the labelled fields as the book prints them.
        var feats = Entries("feat", PackId).Where(f => Regex.IsMatch(f.Source!, @"^pc > Chapter 3: Classes > (Fighter|Rogue) >")).ToList();
        Assert.Equal(173, feats.Count);
        Assert.All(feats, f => Assert.Matches(@"^pc > Chapter 3: Classes > (Fighter|Rogue) > (Fighter|Rogue) Feats$", f.Source!));
        var levels = new long[] { 1, 2, 4, 6, 8, 10, 12, 14, 16, 18, 20 };
        foreach (var (key, perLevel) in new[] { ("fighter", new[] { 8, 11, 10, 12, 10, 13, 8, 8, 6, 3, 3 }), ("rogue", new[] { 7, 8, 11, 10, 13, 6, 8, 5, 7, 3, 3 }) })
        {
            var own = feats.Where(f => Words(f, "traits").Contains(key)).ToList();
            Assert.Equal(perLevel.Sum(), own.Count);
            Assert.Equal(perLevel, levels.Select(l => own.Count(f => (long)f.Properties["level"] == l)));
        }

        Assert.Equal(new[] { 66, 3, 27, 51, 0, 7 }, new[] { "prerequisites", "frequency", "trigger", "requirements", "cost", "special" }.Select(k => feats.Count(f => f.Properties.ContainsKey(k))));
        Assert.Equal(109, feats.Count(f => f.Properties.ContainsKey("actions")));
        // The trait line names shipped traits, except three words the glossary has no definition for (the glossary's list of traits does not hold them, so they stay as written).
        var traitKeys = Entries("trait", PackId).Select(t => t.Id).ToHashSet();
        // (Flourish, press and stance have trait entries since leftovers batch 1: the class key terms' boxes.)
        Assert.Empty(feats.SelectMany(f => Words(f, "traits")).Where(t => !traitKeys.Contains(t)).Distinct());
        Assert.All(feats, f => Assert.Single(Words(f, "traits").Intersect(new[] { "fighter", "rogue" })));
        Assert.Equal(new[] { "blind-fight-fighter", "blind-fight-rogue", "ricochet-stance-fighter", "ricochet-stance-rogue" }, feats.Where(f => f.Id.EndsWith("-fighter") || f.Id.EndsWith("-rogue")).Select(f => f.Id).Order());
        Assert.All(feats, f => Assert.False(Entries("feat", PackId).Any(o => o != f && o.Id == f.Id)));
        // One class feat takes the suffix of its type, because a gear entry has its plain id (the first feat of the pack to do so).
        Assert.Equal(new[] { "mug-feat" }, feats.Where(f => f.Id.EndsWith("-feat", StringComparison.Ordinal)).Select(f => f.Id));
        // A feat that gives a reaction of its own sets it out as the class features' actions are: its name with the action word, a traits line, and a labelled line each.
        Assert.Contains("**Inspired Stratagem (reaction).**\n**Traits.** fortune linguistic\n**Trigger.**", feats.Single(f => f.Id == "inspired-stratagem").Description);
    }

    /// <summary>
    /// The bard, the cleric and the druid (chapter 8b), counted from the document and not from the importer's text handling: 25, 18 and 25 feature rows (the advancement table agrees with them, and its "Nth-rank spells" rows agree with the
    /// spells-per-day table, which the importer checks); 4, 2 and 4 subclasses (the muses, the doctrines and the orders, from the bookmarks); 69, 69 and 63 class feats (headers = trait lines = level markers = the printed list), by level.
    /// The spellcasting fields come from the class's text and its table: the tradition, how it casts, the focus pool, and the 20 rows of cantrips and slots, which are worked out here from the one rule the printed table follows
    /// (a rank opens at its odd level with two slots and has three from the next level; the 10th rank is one slot at the 19th level).
    /// </summary>
    [Fact]
    public void TheSpellcastersCarryTheirTables_FeatureRows_Subclasses_AndFeats_AsPinned()
    {
        var classes = Entries("class", PackId).Where(c => c.Id is "bard-class" or "cleric-class" or "druid-class").OrderBy(c => c.Id, StringComparer.Ordinal).ToList();
        Assert.Equal(new[] { "bard-class", "cleric-class", "druid-class" }, classes.Select(c => c.Id));
        Assert.Equal(8, Entries("class", PackId).Count()); // the fighter and the rogue (8a), these three (8b), the ranger, the witch and the wizard (8c)
        Assert.All(classes, c => Assert.Matches(@"^pc > Chapter 3: Classes > (Bard|Cleric|Druid)$", c.Source!));
        Assert.Equal(new long[] { 8, 8, 8 }, classes.Select(c => Convert.ToInt64(c.Properties["hp"])));
        Assert.Equal(new[] { "cha", "wis", "wis" }, classes.Select(c => (string)c.Properties["keyAttribute"]));
        Assert.Equal(new[] { "occult", "divine", "primal" }, classes.Select(c => (string)c.Properties["tradition"]));
        Assert.Equal(new[] { "spontaneous", "prepared", "prepared" }, classes.Select(c => (string)c.Properties["casting"]));
        Assert.Equal(new long[] { 4, 2, 2 }, classes.Select(c => Convert.ToInt64(c.Properties["extraSkills"])));
        Assert.All(classes, c => Assert.Equal(new[] { "con", "dex" }, Words(c, "savingThrows")));
        Assert.Equal(new[] { true, false, true }, classes.Select(c => c.Properties.ContainsKey("focusPool"))); // the bard's compositions and the druid's orders start a focus pool of 1; the cleric's domains come by a feat
        Assert.All(classes.Where(c => c.Properties.ContainsKey("focusPool")), c => Assert.Equal(1L, Convert.ToInt64(c.Properties["focusPool"])));

        // The table: 20 rows, the same in the three classes (the book prints one for each), and every cell as the printed rule gives it.
        foreach (var c in classes)
        {
            var table = ((IEnumerable<object>)c.Properties["spellcasting"]).Cast<IDictionary<string, object>>().ToList();
            Assert.Equal(Enumerable.Range(1, 20), table.Select(r => (int)Convert.ToInt64(r["level"])));
            foreach (var row in table)
            {
                var level = (int)Convert.ToInt64(row["level"]);
                var slots = Enumerable.Range(1, 10).Select(rank => rank == 10 ? (level >= 19 ? 1 : 0) : level < 2 * rank - 1 ? 0 : level == 2 * rank - 1 ? 2 : 3).ToList();
                var highest = slots.Select((n, i) => n > 0 ? i + 1 : 0).Max();
                Assert.Equal(5L, Convert.ToInt64(row["cantrips"]));
                Assert.Equal(string.Join('/', slots.Take(highest)), Convert.ToString(row["slots"], System.Globalization.CultureInfo.InvariantCulture)); // a single number (levels 1 and 2) loads as a number
                Assert.Equal((long)highest, Convert.ToInt64(row["maxRank"]));
                Assert.Equal((long)slots.Sum(), Convert.ToInt64(row["spells"]));
            }
        }

        // The feature rows: 25, 18 and 25, at the levels the headings give; each has a name, a level and a text with no page or chapter pointer.
        var rows = classes.Select(c => ((IEnumerable<object>)c.Properties["features"]).Cast<IDictionary<string, object>>().ToList()).ToList();
        Assert.Equal(new[] { 25, 18, 25 }, rows.Select(r => r.Count));
        Assert.All(rows.SelectMany(r => r), r =>
        {
            Assert.False(string.IsNullOrWhiteSpace((string)r["name"]));
            Assert.InRange(Convert.ToInt64(r["level"]), 1, 20);
            Assert.False(string.IsNullOrWhiteSpace((string)r["description"]));
            Assert.DoesNotMatch(@"\bpages? \d|Chapter \d|\bCore \d", (string)r["description"]);
        });
        Assert.Equal(new[] { 1, 1, 1, 1, 1, 1, 1, 2, 2, 3, 3, 3, 3, 5, 7, 9, 9, 11, 11, 13, 13, 15, 17, 19, 19 }, rows[0].Select(r => (int)Convert.ToInt64(r["level"])));
        Assert.Equal(new[] { 1, 1, 1, 1, 1, 1, 1, 2, 2, 3, 3, 5, 5, 9, 11, 13, 13, 19 }, rows[1].Select(r => (int)Convert.ToInt64(r["level"])));
        Assert.Equal(new[] { 1, 1, 1, 1, 1, 1, 1, 1, 1, 2, 2, 3, 3, 3, 3, 5, 5, 7, 11, 11, 13, 13, 15, 19, 19 }, rows[2].Select(r => (int)Convert.ToInt64(r["level"])));
        // The druid's secret language is the one feature the pack names in plain words.
        Assert.Equal("Druid Language", (string)rows[2].Single(r => ((string)r["name"]).Contains("Language", StringComparison.Ordinal))["name"]);

        // The subclasses: the four muses, the two doctrines and the four orders. A doctrine is a row at its first level and one for each later doctrine (1 + 5 rows), the warpriest one more (its armor rises with Divine Defense).
        var subclasses = Entries("subclass", PackId).Where(s => (string)s.Properties["class"] is "bard-class" or "cleric-class" or "druid-class").OrderBy(s => s.Id, StringComparer.Ordinal).ToList();
        Assert.Equal(28, Entries("subclass", PackId).Count()); // the 4 rackets (8a), these 10, the 7 patrons and the 7 schools (8c)
        Assert.Equal(new[] { "animal-subclass", "cloistered-cleric", "enigma", "leaf", "maestro", "polymath", "storm", "untamed", "warpriest", "warrior-subclass" }, subclasses.Select(s => s.Id));
        Assert.Equal(new[] { "druid-class", "cleric-class", "bard-class", "druid-class", "bard-class", "bard-class", "druid-class", "druid-class", "cleric-class", "bard-class" }, subclasses.Select(s => (string)s.Properties["class"]));
        Assert.Equal(new[] { 1, 6, 1, 1, 1, 1, 1, 1, 7, 1 }, subclasses.Select(s => ((IEnumerable<object>)s.Properties["features"]).Count()));
        Assert.Equal(new[] { 1, 3, 7, 11, 15, 19 }, ((IEnumerable<object>)subclasses.Single(s => s.Id == "cloistered-cleric").Properties["features"]).Cast<IDictionary<string, object>>().Select(r => (int)Convert.ToInt64(r["level"])));
        Assert.Equal(new[] { 1, 3, 7, 11, 15, 19, 13 }, ((IEnumerable<object>)subclasses.Single(s => s.Id == "warpriest").Properties["features"]).Cast<IDictionary<string, object>>().Select(r => (int)Convert.ToInt64(r["level"])));

        // Every grant names something the sheet has: a ranked list (spell attack and spell DC among them) and its entries, or a list of feats and spells and ids that exist (a feat of the pack, a focus spell of kind focus, a granted spell of the pack).
        var rankedLists = _system.SheetRules!.Ranked.ToDictionary(l => l.Key, l => l.Keys().Select(k => k.Key).ToList(), StringComparer.Ordinal);
        Assert.Contains("spellAttack", rankedLists.Keys);
        Assert.Contains("spellDc", rankedLists.Keys);
        var grants = rows.SelectMany(r => r).Concat(subclasses.SelectMany(s => ((IEnumerable<object>)s.Properties["features"]).Cast<IDictionary<string, object>>()))
            .Where(r => r.ContainsKey("adds")).SelectMany(r => ((IEnumerable<object>)r["adds"]).Cast<IDictionary<string, object>>()).ToList();
        var feats = Entries("feat", PackId).ToDictionary(f => f.Id);
        var spells = Entries("spell", PackId).ToDictionary(s => s.Id);
        var byName = 0;
        Assert.All(grants, g =>
        {
            var to = (string)g["to"];
            var entries = g.TryGetValue("entries", out var e) ? ((IEnumerable<object>)e).Select(x => (string)x).ToList() : new List<string>();
            if (to == "feats") { byName += entries.Count; Assert.All(entries, k => Assert.Contains(k, feats.Keys)); }
            else if (to == "focusSpells") { byName += entries.Count; Assert.All(entries, k => Assert.Equal("focus", (string)spells[k].Properties["kind"])); }
            else if (to == "grantedSpells") { byName += entries.Count; Assert.All(entries, k => Assert.Contains(k, spells.Keys)); }
            else
            {
                Assert.Contains((string)g["rank"], new[] { "trained", "expert", "master", "legendary" });
                if (to == "skills") Assert.All(entries, k => Assert.Contains(k, SkillKeys));
                else if (to == "saves") Assert.All(entries, k => Assert.Contains(k, AttributeWords));
                else { Assert.Contains(to, rankedLists.Keys); Assert.All(entries, k => Assert.Contains(k, rankedLists[to])); }
            }
        });
        // The ranks of the spell attack modifier and the spell DC are always granted together (the book's classes do).
        Assert.Equal(grants.Count(g => (string)g["to"] == "spellAttack"), grants.Count(g => (string)g["to"] == "spellDc"));
        // 21 feats and spells are named by a grant: the bard's composition spell and cantrip, a feat and a spell for each of the four muses and the four orders, the doctrines' two feats and the druid's Shield Block (all by id).
        Assert.Equal(21, byName);
        Assert.Equal(21, grants.Where(g => g["to"] is "feats" or "focusSpells" or "grantedSpells").Sum(g => ((IEnumerable<object>)g["entries"]).Count()));

        // The class feats: 69, 69 and 63, by level (1, 2, 4, ... 20), each carrying its class's key, each with the labelled fields as the book prints them.
        var classFeats = Entries("feat", PackId).Where(f => Regex.IsMatch(f.Source!, @"^pc > Chapter 3: Classes > (Bard|Cleric|Druid) >")).ToList();
        Assert.Equal(201, classFeats.Count);
        Assert.All(classFeats, f => Assert.Matches(@"^pc > Chapter 3: Classes > (Bard|Cleric|Druid) > (Bard|Cleric|Druid) Feats$", f.Source!));
        var levels = new long[] { 1, 2, 4, 6, 8, 10, 12, 14, 16, 18, 20 };
        foreach (var (key, perLevel) in new[] { ("bard", new[] { 7, 8, 8, 7, 7, 7, 5, 6, 4, 5, 5 }), ("cleric", new[] { 7, 8, 6, 6, 9, 5, 6, 7, 5, 6, 4 }), ("druid", new[] { 9, 4, 8, 6, 8, 8, 5, 5, 4, 3, 3 }) })
        {
            var own = classFeats.Where(f => Words(f, "traits").Contains(key)).ToList();
            Assert.Equal(perLevel.Sum(), own.Count);
            Assert.Equal(perLevel, levels.Select(l => own.Count(f => (long)f.Properties["level"] == l)));
        }

        Assert.Equal(new[] { 109, 9, 24, 7, 1, 6 }, new[] { "prerequisites", "frequency", "trigger", "requirements", "cost", "special" }.Select(k => classFeats.Count(f => f.Properties.ContainsKey(k))));
        Assert.Equal(66, classFeats.Count(f => f.Properties.ContainsKey("actions")));
        Assert.All(classFeats, f => Assert.Single(Words(f, "traits").Intersect(new[] { "bard", "cleric", "druid" })));
        // A feat named like one of another class's (or of a spell, a trait, a gear entry) takes a suffix: its class, or the word of its type.
        Assert.Equal(new[] { "cantrip-expansion-bard", "cantrip-expansion-cleric", "effortless-concentration-bard", "effortless-concentration-druid", "reach-spell-bard", "reach-spell-cleric", "reach-spell-druid", "steady-spellcasting-bard", "steady-spellcasting-cleric", "steady-spellcasting-druid" },
            classFeats.Where(f => Regex.IsMatch(f.Id, "-(bard|cleric|druid)$")).Select(f => f.Id).Order());
        Assert.Equal(20, classFeats.Count(f => f.Id.EndsWith("-feat", StringComparison.Ordinal)));
        Assert.Equal(classFeats.Count, classFeats.Select(f => f.Id).Distinct().Count());
        // Two feats whose names held the name of a spell the pack leaves out (it names the setting's deities) are renamed, and their text says what they do: the old ids (by their hashes, as the redaction table names them) are not in the pack.
        var oldIds = new[] { "472252bb4c7b4012a721c1ed9d4461fe6ff721ff79279ca3e87c76f3fec73d4a", "dc537a031d473d69e7aabb7780f02194f4e3d4dedcc581c3606c6e068f46d689" };
        Assert.DoesNotContain(Entries("feat", PackId), f => oldIds.Contains(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(f.Id))).ToLowerInvariant()));
        Assert.Contains(Entries("feat", PackId), f => f.Id == "divine-audience");
        Assert.Contains(Entries("feat", PackId), f => f.Id == "protective-form");
    }

    /// <summary>
    /// The ranger, the witch and the wizard (chapter 8c), counted from the document and not from the importer's text handling: 28, 22 and 23 feature rows (the advancement table agrees with them, its "Nth-rank spells" rows
    /// with the witch's and the wizard's spells-per-day tables); no subclass for the ranger (its hunter's edge is three paragraphs of one feature, with no bookmark of its own), 7 patrons and 7 schools (the children of the
    /// two sections' bookmarks); 61, 39 and 44 class feats (headers = trait lines = level markers = the printed list), by level; the three tiers of the witch's lessons (the section's children) as one rule.
    /// The witch's patron decides the tradition (the class has none, each patron one), the wizard's is arcane; the tables are the same rule as the other spellcasters' (see the test above).
    /// </summary>
    [Fact]
    public void TheRangerTheWitchAndTheWizard_CarryTheirFeatureRows_Subclasses_AndFeats_AsPinned()
    {
        var classes = Entries("class", PackId).Where(c => c.Id is "ranger-class" or "witch-class" or "wizard-class").OrderBy(c => c.Id, StringComparer.Ordinal).ToList();
        Assert.Equal(new[] { "ranger-class", "witch-class", "wizard-class" }, classes.Select(c => c.Id));
        Assert.All(classes, c => Assert.Matches(@"^pc > Chapter 3: Classes > (Ranger|Witch|Wizard)$", c.Source!));
        Assert.Equal(new long[] { 10, 6, 6 }, classes.Select(c => Convert.ToInt64(c.Properties["hp"])));
        Assert.Equal(new[] { "str|dex", "int", "int" }, classes.Select(c => (string)c.Properties["keyAttribute"]));
        Assert.Equal(new long[] { 4, 3, 2 }, classes.Select(c => Convert.ToInt64(c.Properties["extraSkills"])));
        Assert.Equal(new[] { "wis" }, Words(classes[0], "savingThrows"));
        Assert.All(classes.Skip(1), c => Assert.Equal(new[] { "con", "dex" }, Words(c, "savingThrows")));
        // The ranger casts nothing from a table; the witch's tradition is her patron's, so the class holds none; the wizard casts arcane spells. Both prepare their spells, with a focus pool of 1.
        Assert.Equal(new[] { false, false, true }, classes.Select(c => c.Properties.ContainsKey("tradition")));
        Assert.Equal("arcane", (string)classes[2].Properties["tradition"]);
        Assert.Equal(new[] { false, true, true }, classes.Select(c => c.Properties.ContainsKey("casting")));
        Assert.All(classes.Skip(1), c => Assert.Equal("prepared", (string)c.Properties["casting"]));
        Assert.Equal(new[] { false, true, true }, classes.Select(c => c.Properties.ContainsKey("spellcasting")));
        Assert.All(classes.Skip(1), c => Assert.Equal(1L, Convert.ToInt64(c.Properties["focusPool"])));
        foreach (var c in classes.Skip(1))
        {
            var table = ((IEnumerable<object>)c.Properties["spellcasting"]).Cast<IDictionary<string, object>>().ToList();
            Assert.Equal(Enumerable.Range(1, 20), table.Select(r => (int)Convert.ToInt64(r["level"])));
            foreach (var row in table)
            {
                var level = (int)Convert.ToInt64(row["level"]);
                var slots = Enumerable.Range(1, 10).Select(rank => rank == 10 ? (level >= 19 ? 1 : 0) : level < 2 * rank - 1 ? 0 : level == 2 * rank - 1 ? 2 : 3).ToList();
                var highest = slots.Select((n, i) => n > 0 ? i + 1 : 0).Max();
                Assert.Equal(5L, Convert.ToInt64(row["cantrips"]));
                Assert.Equal(string.Join('/', slots.Take(highest)), Convert.ToString(row["slots"], System.Globalization.CultureInfo.InvariantCulture));
                Assert.Equal((long)highest, Convert.ToInt64(row["maxRank"]));
                Assert.Equal((long)slots.Sum(), Convert.ToInt64(row["spells"]));
            }
        }

        // The feature rows, at the levels the headings give (the advancement table agrees); no page or chapter pointer in any text.
        var rows = classes.Select(c => ((IEnumerable<object>)c.Properties["features"]).Cast<IDictionary<string, object>>().ToList()).ToList();
        Assert.Equal(new[] { 28, 22, 23 }, rows.Select(r => r.Count));
        Assert.All(rows.SelectMany(r => r), r =>
        {
            Assert.False(string.IsNullOrWhiteSpace((string)r["name"]));
            Assert.InRange(Convert.ToInt64(r["level"]), 1, 20);
            Assert.False(string.IsNullOrWhiteSpace((string)r["description"]));
            Assert.DoesNotMatch(@"\bpages? \d|Chapter \d|\bCore \d|\bpages \d", (string)r["description"]);
        });
        Assert.Equal(new[] { 1, 1, 1, 1, 1, 1, 2, 3, 3, 3, 5, 5, 5, 7, 7, 7, 9, 9, 11, 11, 11, 13, 15, 15, 15, 17, 19, 19 }, rows[0].Select(r => (int)Convert.ToInt64(r["level"])));
        Assert.Equal(new[] { 1, 1, 1, 1, 1, 1, 2, 2, 3, 3, 5, 5, 7, 9, 11, 11, 13, 13, 15, 17, 19, 19 }, rows[1].Select(r => (int)Convert.ToInt64(r["level"])));
        Assert.Equal(new[] { 1, 1, 1, 1, 1, 1, 1, 2, 2, 3, 3, 5, 5, 7, 9, 11, 11, 13, 13, 15, 17, 19, 19 }, rows[2].Select(r => (int)Convert.ToInt64(r["level"])));
        // The ranger's edge is text of one feature (three paragraphs, no subclass); the 10th-rank slot of the witch and the wizard is a feature of the 19th level.
        Assert.Contains("Hunter's Edge", rows[0].Select(r => (string)r["name"]));
        Assert.Contains(rows[1], r => (string)r["name"] == "Patron's Gift" && Convert.ToInt64(r["level"]) == 19 && ((string)r["description"]).Contains("10th-rank", StringComparison.Ordinal));
        Assert.Contains(rows[2], r => (string)r["name"] == "Archwizard's Spellcraft" && Convert.ToInt64(r["level"]) == 19 && ((string)r["description"]).Contains("10th-rank", StringComparison.Ordinal));
        Assert.Empty(Entries("subclass", PackId).Where(s => (string)s.Properties["class"] == "ranger-class"));

        // The patrons and the schools, from the bookmarks of the two sections: 7 each. A patron names the tradition and the trained skill of its own, and gives a hex cantrip by id; a school gives its initial focus spell by id.
        var patrons = Entries("subclass", PackId).Where(s => (string)s.Properties["class"] == "witch-class").OrderBy(s => s.Id, StringComparer.Ordinal).ToList();
        Assert.Equal(new[] { "patron-of-curses", "patron-of-faith", "patron-of-fate", "patron-of-glyphs", "patron-of-night", "patron-of-the-wilds", "patron-of-winter" }, patrons.Select(s => s.Id));
        Assert.Equal(new[] { "occult", "divine", "occult", "arcane", "occult", "primal", "primal" }, patrons.Select(s => (string)s.Properties["tradition"]));
        Assert.Equal(new[] { "occultism", "religion", "occultism", "arcana", "occultism", "nature", "nature" }, patrons.Select(s => FirstGrant(s, "skills")));
        Assert.Equal(new[] { "evil-eye", "stoke-the-heart", "nudge-fate", "discern-secrets", "shroud-of-night", "wilding-word", "clinging-ice" }, patrons.Select(s => FirstGrant(s, "grantedSpells")));
        Assert.All(patrons, s => Assert.Single((IEnumerable<object>)s.Properties["features"]));
        var schools = Entries("subclass", PackId).Where(s => (string)s.Properties["class"] == "wizard-class").OrderBy(s => s.Id, StringComparer.Ordinal).ToList();
        Assert.Equal(new[] { "school-of-ars-grammatica", "school-of-battle-magic", "school-of-civic-wizardry", "school-of-mentalism", "school-of-protean-form", "school-of-the-boundary", "school-of-unified-magical-theory" }, schools.Select(s => s.Id));
        Assert.Equal(new[] { "protective-wards", "force-bolt", "earthworks", "charming-push", "scramble-body", "fortify-summoning", "hand-of-the-apprentice" }, schools.Select(s => FirstGrant(s, "focusSpells")));
        Assert.All(schools, s => Assert.False(s.Properties.ContainsKey("tradition")));
        var spells = Entries("spell", PackId).ToDictionary(s => s.Id);
        Assert.All(patrons, s => Assert.Equal("cantrip", (string)spells[FirstGrant(s, "grantedSpells")!].Properties["kind"]));
        Assert.All(schools, s => Assert.Equal("focus", (string)spells[FirstGrant(s, "focusSpells")!].Properties["kind"]));
        // A school's curriculum is text, with every name a spell of the pack (the importer checks it): 2 cantrips, 3 spells of the 1st rank (4 for one school), 2 of each rank from the 2nd to the 8th and 1 of the 9th; the school with no curriculum says so.
        foreach (var s in schools.Where(s => s.Id != "school-of-unified-magical-theory"))
        {
            var line = ((string)((IDictionary<string, object>)((IEnumerable<object>)s.Properties["features"]).Single())["description"]).Split('\n').Single(l => l.StartsWith("**Curriculum.** ", StringComparison.Ordinal));
            var counts = line["**Curriculum.** ".Length..].Split(';').Select(seg => seg.Split(": ")[1].Split(", ").Length).ToList();
            Assert.Equal(s.Id == "school-of-ars-grammatica" ? new[] { 2, 4, 2, 2, 2, 2, 2, 2, 2, 1 } : new[] { 2, 3, 2, 2, 2, 2, 2, 2, 2, 1 }, counts);
        }

        Assert.Contains("**No Curriculum.**", (string)((IDictionary<string, object>)((IEnumerable<object>)schools.Single(s => s.Id == "school-of-unified-magical-theory").Properties["features"]).Single())["description"]);

        // The witch's lessons: three tiers, ten lessons, one rule of the category Classes.
        var lessons = Entries("rule", PackId).Single(r => r.Id == "witch-lessons");
        Assert.Equal("pc > Chapter 3: Classes > Witch > Class Features", lessons.Source);
        Assert.Equal("Classes", (string)lessons.Properties["category"]);
        Assert.All(new[] { "Basic Lessons", "Greater Lessons", "Major Lessons" }, tier => Assert.Contains("\n" + tier + "\n", lessons.Description));
        Assert.Equal(10, Regex.Matches(lessons.Description, @"(?m)^Lesson of [A-Z][a-z]+:").Count);

        // Every grant names something the sheet has (as the other classes' do); the hex grants are by id, and the ranks of the spell attack modifier and the spell DC are granted together.
        var rankedLists = _system.SheetRules!.Ranked.ToDictionary(l => l.Key, l => l.Keys().Select(k => k.Key).ToList(), StringComparer.Ordinal);
        var feats = Entries("feat", PackId).ToDictionary(f => f.Id);
        var grants = rows.SelectMany(r => r).Concat(patrons.Concat(schools).SelectMany(s => ((IEnumerable<object>)s.Properties["features"]).Cast<IDictionary<string, object>>()))
            .Where(r => r.ContainsKey("adds")).SelectMany(r => ((IEnumerable<object>)r["adds"]).Cast<IDictionary<string, object>>()).ToList();
        Assert.All(grants, g =>
        {
            var to = (string)g["to"];
            var entries = g.TryGetValue("entries", out var e) ? ((IEnumerable<object>)e).Select(x => (string)x).ToList() : new List<string>();
            if (to == "feats") Assert.All(entries, k => Assert.Contains(k, feats.Keys));
            else if (to is "focusSpells" or "grantedSpells") Assert.All(entries, k => Assert.Contains(k, spells.Keys));
            else
            {
                Assert.Contains((string)g["rank"], new[] { "trained", "expert", "master", "legendary" });
                if (to == "skills") Assert.All(entries, k => Assert.Contains(k, SkillKeys));
                else if (to == "saves") Assert.All(entries, k => Assert.Contains(k, AttributeWords));
                else { Assert.Contains(to, rankedLists.Keys); Assert.All(entries, k => Assert.Contains(k, rankedLists[to])); }
            }
        });
        Assert.Equal(grants.Count(g => (string)g["to"] == "spellAttack"), grants.Count(g => (string)g["to"] == "spellDc"));
        Assert.Equal(14, grants.Count(g => g["to"] is "focusSpells" or "grantedSpells")); // 7 hex cantrips of the patrons and 7 school spells
        // The ranger's spell ranks wait on warden spells, which a feat gives: no grant to the spell attack modifier or the spell DC in its rows (the text says them).
        Assert.DoesNotContain(rows[0].Where(r => r.ContainsKey("adds")).SelectMany(r => ((IEnumerable<object>)r["adds"]).Cast<IDictionary<string, object>>()), g => (string)g["to"] is "spellAttack" or "spellDc");

        // The class feats: 61, 39 and 44, by level (1, 2, 4, ... 20), each carrying its class's key, with the labelled fields as the book prints them.
        var classFeats = Entries("feat", PackId).Where(f => Regex.IsMatch(f.Source!, @"^pc > Chapter 3: Classes > (Ranger|Witch|Wizard) >")).ToList();
        Assert.Equal(144, classFeats.Count);
        Assert.All(classFeats, f => Assert.Matches(@"^pc > Chapter 3: Classes > (Ranger|Witch|Wizard) > (Ranger|Witch|Wizard) Feats$", f.Source!));
        var levels = new long[] { 1, 2, 4, 6, 8, 10, 12, 14, 16, 18, 20 };
        foreach (var (key, perLevel) in new[] { ("ranger", new[] { 6, 5, 8, 6, 5, 7, 5, 4, 5, 6, 4 }), ("witch", new[] { 6, 5, 2, 4, 5, 4, 3, 3, 2, 2, 3 }), ("wizard", new[] { 5, 5, 4, 5, 4, 3, 4, 4, 3, 3, 4 }) })
        {
            var own = classFeats.Where(f => Words(f, "traits").Contains(key)).ToList();
            Assert.Equal(perLevel.Sum(), own.Count);
            Assert.Equal(perLevel, levels.Select(l => own.Count(f => (long)f.Properties["level"] == l)));
        }

        Assert.Equal(new[] { 52, 6, 12, 15, 0, 14 }, new[] { "prerequisites", "frequency", "trigger", "requirements", "cost", "special" }.Select(k => classFeats.Count(f => f.Properties.ContainsKey(k))));
        Assert.Equal(51, classFeats.Count(f => f.Properties.ContainsKey("actions")));
        Assert.All(classFeats, f => Assert.Single(Words(f, "traits").Intersect(new[] { "ranger", "witch", "wizard" })));
        Assert.All(classFeats, f => Assert.DoesNotMatch(@"\bpages? \d|Chapter \d|\bCore \d|\bpages \d", f.Description));
        // A feat named like one of an earlier class's takes its class as a suffix, and no earlier id changes (the earlier ids are in the pack as they were); one more takes the word of its type.
        Assert.Equal(new[] { "animal-companion-ranger", "animal-empathy-ranger", "blind-fight-ranger", "cantrip-expansion-witch", "cantrip-expansion-wizard", "conceal-spell-witch", "conceal-spell-wizard", "counterspell-witch", "counterspell-wizard",
                "effortless-concentration-witch", "effortless-concentration-wizard", "enhanced-familiar-witch", "enhanced-familiar-wizard", "impossible-volley-ranger", "improved-twin-riposte-ranger", "incredible-companion-ranger", "mature-animal-companion-ranger",
                "overwhelming-energy-wizard", "quick-draw-ranger", "quickened-casting-witch", "quickened-casting-wizard", "reach-spell-witch", "reach-spell-wizard", "reflect-spell-witch", "reflect-spell-wizard", "scout-s-warning-ranger", "sense-the-unseen-ranger",
                "side-by-side-ranger", "skirmish-strike-ranger", "specialized-companion-ranger", "steady-spellcasting-witch", "steady-spellcasting-wizard", "twin-parry-ranger", "twin-riposte-ranger", "widen-spell-witch", "widen-spell-wizard" },
            classFeats.Where(f => Regex.IsMatch(f.Id, "-(ranger|witch|wizard)$")).Select(f => f.Id).Order());
        Assert.Equal(new[] { "cackle-feat" }, classFeats.Where(f => f.Id.EndsWith("-feat", StringComparison.Ordinal)).Select(f => f.Id));
        Assert.Equal(Entries("feat", PackId).Count(), Entries("feat", PackId).Select(f => f.Id).Distinct().Count());
        // The patrons' own names are not in the pack: the book's names for them are said by what each lesson is about (the old ids, by their hashes, are not here).
        var oldPatrons = new[] { "6454b7d05fadaab87898b9945ffe843b098efada98fb67ab9979f8349246c341", "a7a53b6efa27bb4d92d44a266eedb06d0682bcb4aefdac986f093f996c264823", "34b9ada5f50c1b9492da463d2d176a9479f1a29247508b4d8a88e2bde04cbe73",
            "1914955bec890d13a6c16f71febfbd7f6f3648304b87e3d9c5d2343535f381cc", "da08377cc35767452fa7808bd4b9b68818d86df8d9bef8fafb7f6b589d930dfe", "c7255f363facedc06042181b9d29b6158720bbe7a95f6df230d33623b2ffd02b", "7da68bc19974a0401f059160811d81275159ffa95af4aa3d86cf20ed97854bc9" };
        Assert.DoesNotContain(Entries("subclass", PackId), s => oldPatrons.Contains(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(s.Id))).ToLowerInvariant()));
    }

    /// <summary>The first entry a subclass's feature rows grant to the sheet's list <paramref name="list"/>, or null.</summary>
    private static string? FirstGrant(ContentEntry subclass, string list) =>
        ((IEnumerable<object>)subclass.Properties["features"]).Cast<IDictionary<string, object>>().Where(r => r.ContainsKey("adds"))
            .SelectMany(r => ((IEnumerable<object>)r["adds"]).Cast<IDictionary<string, object>>()).Where(g => (string)g["to"] == list && g.ContainsKey("entries"))
            .SelectMany(g => ((IEnumerable<object>)g["entries"]).Select(x => (string)x)).FirstOrDefault();

    private static string[] TraitsOf(ContentEntry e) => e.Properties.TryGetValue("traits", out var traits) ? ((IEnumerable<object>)traits).Select(o => (string)o).ToArray() : Array.Empty<string>();

    [Fact]
    public void TheCompanions_TheFamiliarAbilities_AndTheArchetypes_CarryTheirFields_AndTheCountsArePinned()
    {
        // The animal companions: 16 types, each with the fields the book prints for it (the six starting modifiers, hit points, a skill, senses, Speeds, at least one attack, a support benefit and the name of its advanced maneuver).
        var companions = Entries("companion", PackId).OrderBy(c => c.Id, StringComparer.Ordinal).ToList();
        Assert.Equal(new[]
        {
            "ape|Small|3,1,2,-4,2,0|8|intimidation|1|", "arboreal-sapling|Small|3,1,2,-4,2,0|8|stealth|1|uncommon,plant", "badger|Small|2,2,2,-4,2,0|8|survival|2|", "bat|Small|2,3,2,-4,1,0|6|stealth|2|", "bear|Small|3,2,2,-4,1,0|8|intimidation|2|",
            "bird|Small|2,3,1,-4,2,0|4|stealth|2|", "boar|Small|3,1,2,-4,2,0|8|survival|1|", "cat|Small|2,3,1,-4,2,0|4|stealth|2|", "crocodile|Small|3,2,2,-4,1,0|6|stealth|2|", "dromaeosaur|Small|2,3,2,-4,1,0|6|stealth|2|",
            "horse|Medium or Large|3,2,2,-4,1,0|8|survival|1|", "riding-drake|Large|2,1,2,-4,1,2|8|intimidation|2|uncommon,dragon", "scorpion|Small|3,3,1,-4,1,0|6|stealth|2|", "shark|Small|3,2,2,-4,1,0|6|stealth|1|", "snake|Small|3,3,1,-4,1,0|6|stealth|1|",
            "wolf|Small|2,3,2,-4,1,0|6|survival|1|",
        }, companions.Select(c => $"{c.Id}|{c.Properties["size"]}|{string.Join(',', new[] { "str", "dex", "con", "int", "wis", "cha" }.Select(k => c.Properties[k]))}|{c.Properties["hp"]}|{c.Properties["skill"]}|{((IEnumerable<object>)c.Properties["attacks"]).Count()}|{string.Join(',', TraitsOf(c))}"));
        Assert.All(companions, c =>
        {
            Assert.Matches(@"^[a-z]+$", (string)c.Properties["skill"]);
            foreach (var key in new[] { "senses", "speed", "supportBenefit", "advancedManeuver" }) Assert.False(string.IsNullOrWhiteSpace(c.Properties[key] as string), $"{c.Id} {key}");
            Assert.All(((IEnumerable<object>)c.Properties["attacks"]).Cast<IDictionary<string, object>>(), a =>
            {
                Assert.Contains((string)a["kind"], new[] { "melee", "ranged" });
                Assert.Matches(@"^\d+d\d+$", (string)a["damage"]);
                Assert.Matches(@"^[a-z]+$", (string)a["damageType"]);
            });
            // The maneuver the line names is the action the entry's text sets out.
            Assert.Contains((string)c.Properties["advancedManeuver"] + " (", c.Description);
        });
        Assert.Equal(new[] { "crocodile", "horse", "riding-drake", "scorpion", "shark" }.Concat(new[] { "cat" }).Order(), companions.Where(c => c.Properties.ContainsKey("special")).Select(c => c.Id).Order());
        Assert.Equal(new[] { "arboreal-sapling" }, companions.Where(c => c.Properties.ContainsKey("access")).Select(c => c.Id));

        // The familiar abilities: 21 of the familiar's and 10 of the master's, each a name and a text; a name that is a trait, a spell or a rule of the pack takes the word of its type.
        var abilities = Entries("familiar-ability", PackId).ToList();
        Assert.Equal(31, abilities.Count);
        Assert.Equal(new[] { 21, 10 }, new[] { "familiar", "master" }.Select(k => abilities.Count(a => (string)a.Properties["kind"] == k)));
        Assert.Equal(new[] { "construct-familiar-ability", "dragon-familiar-ability", "elemental-familiar-ability", "fungus-familiar-ability", "plant-familiar-ability", "plant-form-familiar-ability", "spellcasting-familiar-ability" },
            abilities.Where(a => a.Id.EndsWith("-familiar-ability", StringComparison.Ordinal)).Select(a => a.Id).Order());

        // The archetypes: one for each of the eight classes, each naming its class, with the feats that name it: 9, 7, 8, 6, 5, 7, 7 and 8, the dedication feat (level 2, with the archetype, dedication and multiclass traits) one of them.
        var archetypes = Entries("archetype", PackId).OrderBy(a => a.Id, StringComparer.Ordinal).ToList();
        var classes = Entries("class", PackId).Select(c => c.Id).ToHashSet();
        Assert.Equal(new[] { "bard-archetype", "cleric-archetype", "druid-archetype", "fighter-archetype", "ranger-archetype", "rogue-archetype", "witch-archetype", "wizard-archetype" }, archetypes.Select(a => a.Id));
        Assert.All(archetypes, a => Assert.Equal(a.Id.Replace("-archetype", "-class", StringComparison.Ordinal), (string)a.Properties["class"]));
        Assert.All(archetypes, a => Assert.Contains((string)a.Properties["class"], classes));
        var feats = Entries("feat", PackId).Where(f => f.Properties.ContainsKey("archetype")).ToList();
        Assert.Equal(57, feats.Count);
        Assert.All(feats, f => Assert.Matches(@"^pc > Chapter 3: Classes > Archetypes > (Bard|Cleric|Druid|Fighter|Ranger|Rogue|Witch|Wizard)$", f.Source!));
        var levels = new long[] { 2, 4, 6, 8, 10, 12, 18 };
        foreach (var (id, perLevel) in new[] { ("bard", new[] { 1, 2, 2, 2, 0, 1, 1 }), ("cleric", new[] { 1, 2, 1, 1, 0, 1, 1 }), ("druid", new[] { 1, 3, 1, 1, 0, 1, 1 }), ("fighter", new[] { 1, 3, 1, 0, 0, 1, 0 }),
            ("ranger", new[] { 1, 2, 1, 0, 0, 1, 0 }), ("rogue", new[] { 1, 2, 1, 1, 1, 1, 0 }), ("witch", new[] { 1, 2, 1, 1, 0, 1, 1 }), ("wizard", new[] { 1, 3, 1, 1, 0, 1, 1 }) })
        {
            var own = feats.Where(f => (string)f.Properties["archetype"] == id + "-archetype").ToList();
            Assert.Equal(perLevel.Sum(), own.Count);
            Assert.Equal(perLevel, levels.Select(l => own.Count(f => (long)f.Properties["level"] == l)));
            Assert.Single(own, f => TraitsOf(f).Contains("dedication"));
            Assert.Equal(new[] { "archetype", "dedication", "multiclass" }, TraitsOf(own.Single(f => TraitsOf(f).Contains("dedication"))));
            Assert.Equal(2L, own.Single(f => TraitsOf(f).Contains("dedication")).Properties["level"]);
        }

        Assert.Equal(new[] { 8, 19, 9, 7, 1, 8, 5 }, levels.Select(l => feats.Count(f => (long)f.Properties["level"] == l)));
        Assert.All(feats, f => Assert.Contains("archetype", TraitsOf(f)));
        Assert.All(feats, f => Assert.True(f.Properties.ContainsKey("prerequisites"), f.Id));
        Assert.Equal(9, feats.Count(f => f.Properties.ContainsKey("special")));
        Assert.DoesNotContain(feats, f => f.Properties.ContainsKey("actions"));
        // Five feats are named with another word than the book's (the word is one an earlier row removed); their old ids are not in the pack.
        Assert.Equal(new[] { "arcane-scope", "divine-scope", "occult-scope", "patron-s-scope", "primal-scope" }, feats.Where(f => f.Id.EndsWith("-scope", StringComparison.Ordinal)).Select(f => f.Id).Order());
        var oldIds = new[] { "76369ec704fa9e1cc1710f7a7037c16a7b8f5a7056d06e822764d93082af7cea", "136fcc71545e942484c25b2fbfc77aa3e9cfcbb09d77bc9724c47b5d5580719c", "7f94836296f958f8c5d75f0141f9e3216017a4d890cbbe1407748fc2036cb595",
            "67fb81f2fbbfd7026875bf63394a1bc8f18edb7a3100e77f1b3e661f72f19e56", "ffcffb812c474bd8e910d197f80212004118ec8a5563ed5cee7dae9e5f50a99d" };
        Assert.DoesNotContain(Entries("feat", PackId), f => oldIds.Contains(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(f.Id))).ToLowerInvariant()));
        // A prerequisites line that wraps over three lines set around art is whole (a formula opens its last line), the same in the fighter's and the ranger's feat of hit points.
        var resiliency = new[] { "fighter-resiliency", "ranger-resiliency" }.Select(id => (string)feats.Single(f => f.Id == id).Properties["prerequisites"]).ToArray();
        Assert.EndsWith("Constitution modifier", resiliency[1]);
        Assert.Equal(resiliency[0].Replace("Fighter", "Ranger", StringComparison.Ordinal), resiliency[1]);
        // An archetype's source is its own heading.
        Assert.All(archetypes, a => Assert.Equal("pc > Chapter 3: Classes > Archetypes > " + a.Name, a.Source));
        Assert.Equal(Entries("feat", PackId).Count(), Entries("feat", PackId).Select(f => f.Id).Distinct().Count());

        // The rules: 9 of the companions, 6 of the familiars and 7 of the archetypes; no pointer to a page, a chapter, a sidebar or another book is left in any entry of the three sections.
        var rules = Entries("rule", PackId).Where(r => Regex.IsMatch(r.Source!, @"^pc > Chapter 3: Classes > (Companions|Familiars|Archetypes)")).ToList();
        Assert.Equal(new[] { 9, 6, 7 }, new[] { "Companions", "Familiars", "Archetypes" }.Select(s => rules.Count(r => r.Source!.StartsWith("pc > Chapter 3: Classes > " + s, StringComparison.Ordinal))));
        Assert.All(rules.Concat(companions).Concat(abilities).Concat(archetypes).Concat(feats), e =>
            Assert.DoesNotMatch(@"\bpages? \d|Chapter \d|\bsidebar\b|\bother (books|sources)\b|\bthis book\b", e.Description));
        Assert.Equal(22 + 16 + 31 + 8 + 57, rules.Count + companions.Count + abilities.Count + archetypes.Count + feats.Count);
    }

    [Fact]
    public void TheRulesOfPlay_AndTheBasicAndExplorationActions_CarryTheirCountsPinned()
    {
        // Chapter 9, the rules of "Playing the Game": each section titled in the section font is a rule (its own text, or its whole range with its children folded as paragraphs), a sidebar that states rules is a rule too.
        var rules = Entries("rule", PackId).Where(r => r.Source!.StartsWith("pc > Chapter 8: Playing the Game", StringComparison.Ordinal)).ToList();
        Assert.Equal(88, rules.Count);
        Assert.All(rules, r => Assert.Equal("Playing the Game", (string)r.Properties["category"]));
        var perSection = rules.GroupBy(r => r.Source!.Split(" > ").ElementAtOrDefault(2) ?? "(the chapter)").ToDictionary(g => g.Key, g => g.Count());
        Assert.Equal(new Dictionary<string, int>
        {
            ["(the chapter)"] = 2, ["Making Choices"] = 1, ["Rules Overview"] = 2, ["Checks"] = 14, ["Damage Rolls"] = 5, ["Immunity, Weakness, and Resistance"] = 4, ["Hit Points, Healing, and Dying"] = 5,
            ["Hero Points"] = 2, ["Actions"] = 11, ["Movement"] = 8, ["Effects"] = 1, ["Area"] = 5, ["Afflictions"] = 6, ["Perception and Detection"] = 6, ["Encounter Mode"] = 6, ["Exploration Mode"] = 4, ["Downtime Mode"] = 6,
        }, perSection);

        // 13 sidebars state rules and are taken (11 more are left out: examples, advice and lists that repeat other entries); each is named by its bookmark's path.
        var sidebars = rules.Where(r => r.Source!.Contains("Sidebar", StringComparison.Ordinal)).Select(r => r.Id).Order().ToList();
        Assert.Equal(new[]
        {
            "aid-details", "combat-in-three-dimensions", "counteract-checks", "damage-types", "detecting-with-other-senses", "flat-checks", "fortune-and-misfortune", "game-conventions", "in-depth-action-rules",
            "reactions-to-movement", "secret-check-rolls", "speaking", "tiny-creatures-and-flanking",
        }, sidebars);
        Assert.Equal("pc > Chapter 8: Playing the Game > Checks > Sidebars: Flat Checks & Secret Checks > Flat Checks", rules.Single(r => r.Id == "flat-checks").Source);
        Assert.Equal("pc > Chapter 8: Playing the Game > Checks > Sidebars: Flat Checks & Secret Checks > Secret Checks", rules.Single(r => r.Id == "secret-check-rolls").Source);

        // The ids: a name that is a shipped trait, condition, spell or familiar ability takes the suffix, and a name that is another rule's takes a name of its own (5 sections, 2 sidebars, the section of the checks).
        Assert.Equal(new[] { "death-rule", "dying-rule", "light-rule", "resistance-rule", "structure-rule" }, rules.Where(r => r.Id.EndsWith("-rule", StringComparison.Ordinal)).Select(r => r.Id).Order());
        Assert.Equal(new[] { "armor-class-and-saving-throws", "counteract-checks", "hit-points-and-healing", "how-checks-work", "how-damage-works", "making-attack-rolls", "secret-check-rolls" },
            rules.Where(r => r.Id is "armor-class-and-saving-throws" or "counteract-checks" or "hit-points-and-healing" or "how-checks-work" or "how-damage-works" or "making-attack-rolls" or "secret-check-rolls").Select(r => r.Id).Order());

        // The section that held the product line's name is called by a plain word, and nothing of the chapter says the name, a page, a chapter or another book.
        var baseline = rules.Single(r => r.Name == "Baseline");
        Assert.Equal("baseline", baseline.Id);
        Assert.Equal("pc > Chapter 8: Playing the Game", baseline.Source);
        Assert.All(rules, r => Assert.DoesNotMatch(@"\bpages? \d|Chapter \d|\bsidebar\b|\bother books\b|\bthis book\b|\b[A-Z]{2,} Core\b|\(\d{3}\)", r.Description)); // the product line and the other books are on the denylist by hash (TheGeneratedPacksPassBothChecks)

        // A sentence that named a plane of the cosmology where the rules mean the energy is said by the energy: no rule says a damage type as a name after "the" (the damage types are the words the damage types rule lists).
        var typeWords = Regex.Matches(rules.Single(r => r.Id == "damage-types").Description, @"(?i)\b([a-z]{3,}) damage\b").Select(m => m.Groups[1].Value.ToLowerInvariant()).ToHashSet();
        Assert.True(typeWords.Count >= 8, string.Join(",", typeWords));
        Assert.All(rules, r => Assert.DoesNotContain(Regex.Matches(r.Description, @"(?<=[a-z,;] )the ([A-Z][a-z]+)\b").Select(m => m.Groups[1].Value.ToLowerInvariant()), typeWords.Contains));

        // The sidebars read whole: the counteract sidebar's four degrees and its table are its own (the rules before and after it have none), the action the movement sidebar reproduces is the sidebar's, the list of the
        // 3D sidebar ends before the paragraph after it, a formula is no label, numbered steps are one line each, and the death-effects paragraph is whole (the hero point box is read after it).
        static int Degrees(string text) => text.Split('\n').Count(l => Regex.IsMatch(l, @"^\s*\*\*(Critical Failure|Critical Success|Failure|Success)\.\*\*"));
        Assert.Equal(4, Degrees(rules.Single(r => r.Id == "counteract-checks").Description));
        Assert.Contains("Counteract Table", rules.Single(r => r.Id == "counteract-checks").Description);
        Assert.Equal(0, Degrees(rules.Single(r => r.Id == "removing-afflictions").Description) + Degrees(rules.Single(r => r.Id == "tactical-movement").Description));
        Assert.Equal(4, rules.Where(r => r.Source!.Contains("Sidebar", StringComparison.Ordinal)).Sum(r => Degrees(r.Description))); // the degrees of success of all the taken sidebars: the counteract sidebar's
        Assert.Contains("REACTIVE STRIKE", rules.Single(r => r.Id == "reactions-to-movement").Description);
        Assert.DoesNotContain("REACTIVE STRIKE", rules.Single(r => r.Id == "tactical-movement").Description);
        var threeD = rules.Single(r => r.Id == "combat-in-three-dimensions").Description.Split('\n').ToList();
        Assert.StartsWith("• ", threeD[^3]);
        Assert.StartsWith("In underwater", threeD[^2]); // a paragraph of its own, after the list
        Assert.All(rules, r => Assert.DoesNotMatch(@"\*\*[^*\n]*=[^*\n]*\*\*|\*\*[A-Z][a-z]+\.\*\* \((?!\d)", r.Description)); // no formula cut into a label and the rest
        Assert.Equal(6, rules.Single(r => r.Id == "how-damage-works").Description.Split('\n').Length); // two paragraphs and the 4 steps, one line each
        Assert.Equal(7, rules.Single(r => r.Id == "how-checks-work").Description.Split('\n').Length); // the lead, the 4 steps and two paragraphs
        var death = rules.Single(r => r.Id == "instant-death").Description.Split('\n').ToList();
        Assert.True(death.IndexOf("Heroic Recovery") > death.FindIndex(l => l.StartsWith("You die instantly", StringComparison.Ordinal)));

        // The actions: 16 basic (a heading each, in one group), 10 specialty basic (the other group) and 10 exploration activities; the exploration activities have no icon and the basic ones all have one.
        var actions = Entries("action", PackId).Where(a => a.Source!.StartsWith("pc > Chapter 8: Playing the Game", StringComparison.Ordinal)).ToList();
        Assert.Equal(36, actions.Count);
        var basic = new[] { "aid", "crawl", "delay", "drop-prone", "escape", "interact", "leap", "ready", "release", "seek", "sense-motive", "stand", "step", "stride", "strike", "take-cover" };
        var specialty = new[] { "arrest-a-fall", "avert-gaze", "burrow", "dismiss", "fly-action", "grab-an-edge", "mount", "point-out", "raise-a-shield", "sustain" };
        var exploration = new[] { "avoid-notice", "defend", "detect-magic-action", "follow-the-expert", "hustle", "investigate", "repeat-a-spell", "scout-action", "search", "sustain-an-effect" };
        Assert.Equal(basic.Concat(specialty).Order(), actions.Where(a => a.Source!.EndsWith("Actions > Basic Actions", StringComparison.Ordinal)).Select(a => a.Id).Order());
        Assert.Equal(exploration.Order(), actions.Where(a => a.Source!.EndsWith("Exploration Mode > Exploration Activities", StringComparison.Ordinal)).Select(a => a.Id).Order());
        Assert.Equal(new[] { "detect-magic-action", "fly-action", "scout-action" }, actions.Where(a => a.Id.EndsWith("-action", StringComparison.Ordinal)).Select(a => a.Id).Order()); // named like a spell, a trait or a spell's cast: the suffix
        Assert.All(actions, a => Assert.False(a.Properties.ContainsKey("skill"), a.Id)); // a basic action belongs to no skill
        Assert.All(actions, a => Assert.Equal("untrained", (string)a.Properties["proficiency"])); // anyone can use it
        Assert.Equal(new[] { 20, 1, 3, 2, 10 }, new[] { "one", "two", "reaction", "free", null }.Select(c => actions.Count(a => (a.Properties.TryGetValue("actions", out var v) ? (string)v : null) == c)));
        Assert.Equal(new[] { 4, 11, 0 }, new[] { "trigger", "requirements", "frequency" }.Select(k => actions.Count(a => a.Properties.ContainsKey(k))));
        // 36 headings, 30 of them with a trait line and 26 with an action icon (the importer counts them from the document; the exploration activities have no icon, six basic ones no trait line).
        Assert.Equal(30, actions.Count(a => a.Properties.ContainsKey("traits")));
        Assert.Equal(26, actions.Count(a => a.Properties.ContainsKey("actions")));
        Assert.Equal(18, actions.Sum(a => a.Description!.Split('\n').Count(l => Regex.IsMatch(l, @"^\*\*(Critical Failure|Critical Success|Failure|Success)\.\*\*"))));
        var traitKeys = Entries("trait", PackId).Select(e => e.Id).ToHashSet();
        Assert.All(actions.SelectMany(TraitsOf), key => Assert.Contains(key, traitKeys));
    }

    [Fact]
    public void TheIntroductionsRules_AreRulesOfTheirSections_AndTheCountsArePinned()
    {
        // Chapter 9, second half: the rules parts of the introduction. Every heading in the section font is a rule (its own text, or its whole range) and so is each child that a player looks up; the
        // sections that other chapters already hold (the overviews of the ancestries and the classes, the sample character), the setting, the religion, the key terms and the example of play are left out.
        var rules = Entries("rule", PackId).Where(r => r.Source!.StartsWith("pc > Chapter 1: Introduction", StringComparison.Ordinal)).ToList();
        Assert.Equal(52, rules.Count);
        Assert.All(rules, r => Assert.Equal("Introduction", (string)r.Properties["category"]));
        var perSection = rules.GroupBy(r => r.Source!.Split(" > ")[2]).ToDictionary(g => g.Key, g => g.Count());
        Assert.Equal(new Dictionary<string, int> { ["Basics of Play"] = 3, ["Playing the Game"] = 4, ["Format of Rules"] = 3, ["Character Creation"] = 40, ["Leveling Up"] = 2 }, perSection);
        // By step (a step is told by its number; "Sidebars" is the bookmark of the two sidebars of the choices of ancestry): the first step holds its own text, the two kinds of attribute, the allies and its box of the sheet, step 9 its sidebar.
        var perStep = rules.Where(r => r.Source!.Split(" > ")[2] == "Character Creation").GroupBy(r => r.Source!.Split(" > ").ElementAtOrDefault(3)?.Split(':')[0] ?? "(own)").ToDictionary(g => g.Key, g => g.Count());
        Assert.Equal(new Dictionary<string, int>
        {
            ["(own)"] = 1, ["Step 1"] = 15, ["Step 2"] = 1, ["Step 3"] = 1, ["Step 4"] = 1, ["Sidebars"] = 2, ["Step 5"] = 1, ["Step 6"] = 1, ["Step 7"] = 1, ["Step 8"] = 1, ["Step 9"] = 6, ["Step 10"] = 9,
        }, perStep);

        // The importer counts the bookmarks below the five taken sections from the document and writes the counts into the report: 65 = 47 that are an entry's own + 6 headings inside a taken path (the four kinds of action
        // and the two kinds of edict) + 12 of the three sections left out (the two overviews, and the sample character with its nine step bookmarks); 7 sidebars, 5 taken and 2 left out. The 47 entries and the 5 sidebars are the 52 rules.
        var report = File.ReadAllText(Path.Combine(PackFolder, "import-report.yaml"));
        var counted = Regex.Matches(report, @"^    (bookmarks|own|folded|leftOut|sidebarsTaken|sidebarsLeftOut): (\d+)$", RegexOptions.Multiline).ToDictionary(m => m.Groups[1].Value, m => int.Parse(m.Groups[2].Value));
        Assert.Equal(new Dictionary<string, int> { ["bookmarks"] = 65, ["own"] = 47, ["folded"] = 6, ["leftOut"] = 12, ["sidebarsTaken"] = 5, ["sidebarsLeftOut"] = 2 }, counted);
        Assert.Equal(counted["bookmarks"], counted["own"] + counted["folded"] + counted["leftOut"]);
        var sidebars = rules.Where(r => r.Source!.Contains("Sidebar", StringComparison.Ordinal)).ToList();
        Assert.Equal(counted["own"] + counted["sidebarsTaken"], rules.Count);
        Assert.Equal(counted["sidebarsTaken"], sidebars.Count);
        Assert.Equal(new[] { "alternate-ancestry-boosts", "character-sheet-notes", "leveling-up-checklist", "spells-and-spellcasting", "voluntary-flaws" }, sidebars.Select(r => r.Id).Order());
        Assert.Equal("pc > Chapter 1: Introduction > Character Creation > Sidebars: Alternate Ancestry Boosts & Optional: Voluntary Flaws > Optional: Voluntary Flaws", rules.Single(r => r.Id == "voluntary-flaws").Source); // named without its prefix, sourced by the bookmark's title
        Assert.DoesNotContain(rules, r => r.Source!.Contains("Sample Character", StringComparison.Ordinal) || r.Source.Contains("Key Terms", StringComparison.Ordinal) || r.Source.EndsWith("> Ancestries", StringComparison.Ordinal) || r.Source.EndsWith("> Classes", StringComparison.Ordinal));

        // The six attribute modifiers are a rule each, after the rule that opens them; the steps are numbered in the order of the creation.
        Assert.Equal(new[] { "charisma", "constitution", "dexterity", "intelligence", "strength", "wisdom" }, rules.Where(r => r.Source!.Contains("> The Six Attribute Modifiers > ", StringComparison.Ordinal)).Select(r => r.Id).Order());
        Assert.Equal(Enumerable.Range(1, 10).Select(n => $"step-{n}-").Order(), rules.Where(r => Regex.IsMatch(r.Id, @"^step-\d+-")).Select(r => Regex.Match(r.Id, @"^step-\d+-").Value).Order());

        // The ids: a name that is a shipped trait or condition takes the suffix (2), and a name that is another rule's takes a name of its own (the overview of play, and four steps of the calculation and the details).
        Assert.Equal(new[] { "downtime-rule", "exploration-rule" }, rules.Where(r => r.Id.EndsWith("-rule", StringComparison.Ordinal)).Select(r => r.Id).Order());
        Assert.Equal(new[] { "bulk-limit", "perception-modifier", "playing-the-game-overview", "skill-modifiers", "starting-hero-points" },
            rules.Where(r => r.Id is "bulk-limit" or "perception-modifier" or "playing-the-game-overview" or "skill-modifiers" or "starting-hero-points").Select(r => r.Id).Order());

        // Nothing says a page, a chapter, the glossary (in any case), a later chapter, a sidebar or a picture of the sheet by number, and a step's box of the sheet is a paragraph of the step (step 1's is an entry of its own).
        Assert.All(rules, r => Assert.DoesNotMatch(new Regex(@"\bpages? \d|Chapters? \d|\bsidebar\b|\bother (books|sources)\b|\bthis book\b|\.com\b|\bglossary\b|\blater chapters?\b", RegexOptions.IgnoreCase), r.Description));
        Assert.Contains("Character Sheet", rules.Single(r => r.Id == "step-3-select-an-ancestry").Description);

        // The rule of the steps' text reads whole: a sentence the extraction cut where a line ended short is one sentence, the doubled symbols of the action kinds are said once, and the attribute overview's four
        // choices are a paragraph each.
        Assert.Contains("so your AC, attack", rules.Single(r => r.Id == "leveling-up").Description);
        Assert.Contains("failure (sometimes", rules.Single(r => r.Id == "playing-the-game-overview").Description);
        Assert.DoesNotContain("[1 action] [1 action]", rules.Single(r => r.Id == "understanding-actions").Description);
        Assert.Equal(5, rules.Single(r => r.Id == "attribute-modifier-overview").Description.Split('\n').Length);
        Assert.Equal(8, rules.Single(r => r.Id == "leveling-up-checklist").Description.Split('\n').Length); // the lead and its 7 items
        Assert.StartsWith("Each attribute modifier starts", rules.Single(r => r.Id == "attribute-modifier-overview").Description, StringComparison.Ordinal);
    }

    [Fact]
    public void ThePackHoldsNothingElse_AndTheReportAgrees()
    {
        const int total = 45 + 164 + 126 + 33 + 50 + 324 + 35 + 147 + 19 + 7 + 38 + 16 + 83 + 16 + 124 + 1 + 8 + 45 + 143 + 4 + 43 + 7 + 40 + 7 + 2 + 4 + 173 + 3 + 10 + 201 + 1 + 3 + 14 + 144 + 22 + 16 + 31 + 8 + 57 + 88 + 36 + 52 + 29 + 9; // leftovers batch 3: the 9 languages (see TheLanguagesAreRulesOfTheirCategory_AndTheNineLanguagesAreThePinnedOnes); leftovers batch 1: 29 rules of sidebars (see the rule pin above) (its 39 traits are in the trait term); chapter 9b: the 52 rules of the introduction (see TheIntroductionsRules_AreRulesOfTheirSections_AndTheCountsArePinned); chapter 9: 88 rules (75 of sections, 13 of sidebars...) and 36 actions (see TheRulesOfPlay_AndTheBasicAndExplorationActions_CarryTheirCountsPinned); 22 rules, 16 companions, 31 familiar abilities, 8 archetypes and their 57 feats (chapter 8d); the lessons rule, 3 classes, 14 subclasses and 144 class feats (chapter 8c); 16 gear rules and 124 gear entries (chapter 6b); then the ancestry rules, 8 ancestries, 45 heritages and 143 ancestry feats (chapter 7a); then 4 versatile heritages, their 43 feats, 7 rules and 40 backgrounds (chapter 7b); then 7 rules, 2 classes, 4 subclasses and 173 class feats (chapter 8a)
        Assert.Equal(total, AllEntries(PackId).Count());

        // import-report.yaml holds counts and ids only; its totals are the importer's own and must match what loaded.
        var report = File.ReadAllText(Path.Combine(PackFolder, "import-report.yaml"));
        var reported = Regex.Matches(report, @"^  entries: (\d+)$", RegexOptions.Multiline).Sum(m => int.Parse(m.Groups[1].Value));
        Assert.Equal(total, reported);
        Assert.DoesNotMatch(@"(?m)^  pageReferencesLeft: [1-9]", report);
    }

    [Fact]
    public void EveryEntryNamesItsChapterAndSection_AndCarriesNoHomebrewTag()
    {
        Assert.All(AllEntries(PackId), e =>
        {
            Assert.Matches(@"^pc > (Conditions Appendix( > [A-Za-z :&]+){0,3}|Glossary & Index|Chapter [A-Za-z0-9:& ]+( > [A-Za-z0-9: ,'!&()-]+){0,5})$", e.Source!); // chapters 1 to 7b (a title may end in an exclamation mark, or hold a short name in parentheses: the introduction's step 10) (the ancestries chapter's title has an ampersand) (the chapter title is the book's, with its number, then up to a section and a skill or a child section, and the rituals' rules are four deep; a title may have a comma or a hyphen); a later chapter widens this
            Assert.DoesNotContain("homebrew", e.Tags);
            Assert.DoesNotMatch(@"(?<!Chapter )(?<!Step )(?<!D)(?<!\d)\d", e.Source!); // no page numbers (a chapter's own number, a step's and the d20's are not one)
        });
    }

    [Fact]
    public void EveryFourDegreesEntryIsEitherHomebrewOrSourced_Never_Both_NorNeither()
    {
        var entries = AllEntries(PackId, HomebrewId).ToList();

        Assert.NotEmpty(entries);
        Assert.All(entries, e =>
        {
            var homebrew = e.Tags.Contains("homebrew");
            var sourced = !string.IsNullOrWhiteSpace(e.Source);
            Assert.True(homebrew ^ sourced, $"{e.PackId}:{e.Id} must have exactly one of the homebrew tag and a source line");
        });
    }

    [Fact]
    public void NoIdClashesWithTheHomebrewPack_OrRepeatsAcrossTypes()
    {
        var rules = _system.EntityTypes.SelectMany(t => Entries(t.Type, PackId).Select(e => (t.Type, e.Id))).ToList();
        var homebrew = _system.EntityTypes.SelectMany(t => Entries(t.Type, HomebrewId).Select(e => (t.Type, e.Id))).ToList();

        Assert.Empty(rules.Intersect(homebrew));
        Assert.Empty(rules.Select(r => r.Id).Intersect(homebrew.Select(h => h.Id)));
        Assert.Equal(rules.Count, rules.Select(r => r.Id).Distinct().Count());
    }

    [Fact]
    public void NoTraitIdClashesWithAnyOtherEntryOfTheFourDegreesPacks_OrWithAConditionOrSkillKey()
    {
        var traits = Entries("trait", PackId).Select(e => e.Id).ToList();
        var others = _system.EntityTypes.Where(t => t.Type != "trait").SelectMany(t => Entries(t.Type, PackId, HomebrewId).Select(e => e.Id)).ToHashSet();
        var keys = _system.Conditions.Concat(_system.SheetRules?.Skills?.List.Select(s => s.Key) ?? Enumerable.Empty<string>()).Select(k => k.ToLowerInvariant()).ToHashSet();

        Assert.Equal(traits.Count, traits.Distinct().Count());
        Assert.Empty(traits.Where(others.Contains));
        Assert.Empty(traits.Where(keys.Contains));
        Assert.Empty(Entries("trait", HomebrewId).Select(e => e.Id).Intersect(traits));
    }

    [Fact]
    public void ThePackCarriesTheOrcLicenceBlock_AndDesignatesNoReservedMaterial()
    {
        var license = _registry.GetPack(PackId)!.License;

        Assert.NotNull(license);
        Assert.Equal("ORC", license!.Name);
        Assert.True(license.Modified);
        // The player book's credit, copied from the book's notice: the system's line opens with it and goes on with the monster book's (DegreesCreaturesPackTests).
        Assert.StartsWith(license.Attribution!, _system.License!.Attribution);
        Assert.StartsWith("This product is based on the following Licensed Material: ", license.Attribution);
        foreach (var prefix in new[] { "ORC Notice:", "Expressly Designated Licensed Material:" })
        {
            Assert.Equal(_system.License.Notices.Single(n => n.StartsWith(prefix, StringComparison.Ordinal)), license.Notices.Single(n => n.StartsWith(prefix, StringComparison.Ordinal)));
        }

        Assert.Contains(license.Notices, n => n.StartsWith("Reserved Material:", StringComparison.Ordinal) && n.Contains("designates no Reserved Material of its own"));
        Assert.DoesNotContain(license.Notices, n => n.Contains("homebrew", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ThePackIsNotBundled_AndStaysOutOfReleasesWithItsSystem()
    {
        var bundled = File.ReadAllLines(Path.Combine(TestPaths.ContentRoot, "systems", "bundled.txt")).Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith('#'));

        Assert.DoesNotContain(SystemId, bundled);
        Assert.DoesNotContain("rules-core", bundled);
        Assert.DoesNotContain(PackId, bundled);
    }
}
