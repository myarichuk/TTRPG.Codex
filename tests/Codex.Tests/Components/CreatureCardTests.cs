using Bunit;
using Codex.Localization;
using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Runtime;
using Codex.Rules;
using Codex.Rules.Systems;
using Codex.Web.Components.Shared;
using Codex.Web.Services;
using Microsoft.Extensions.DependencyInjection;
using YamlDotNet.Serialization;

namespace Codex.Tests.Components;

/// <summary>
/// MC-1 of docs/DEGREES_IMPORT_DESIGN.md ("The creature card"): the stat block of a creature of a system whose attributes are modifiers. Every creature here is
/// invented for the test and named by what it is. The srd5e monster keeps its own card.
/// </summary>
public class CreatureCardTests : ComponentTestBase
{
    private const string SystemId = "four-degrees";
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);
    private static readonly SystemDefinition Degrees = SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", SystemId, "system.yaml"));
    private static readonly SystemDefinition Srd = SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", "srd5e", "system.yaml"));

    private readonly ContentRegistry registry = new();

    public CreatureCardTests()
    {
        Services.AddSingleton<IContentRegistry>(registry);
        Register("language", "test-language-a", "First test language");
        Register("spell", "test-bolt", "Test bolt");
        Register("spell", "test-light", "Test light");
        Register("trait", "beast", "Beast");
    }

    private void Register(string type, string id, string name) =>
        registry.RegisterEntry(new ContentEntry { Id = id, Name = name, Type = type, SystemId = SystemId, PackId = "test-pack" }, 0);

    private const string FullYaml = """
        level: 4
        family: Test family
        traits: [uncommon, medium, beast]
        size: medium
        rarity: uncommon
        perceptionBonus: 11
        senses: low-light vision
        languages: [test-language-a, test-language-unshipped]
        printedSkills:
          - { skill: athletics, bonus: 12 }
          - { skill: "lore:river trade", bonus: 9, note: only by day }
        str: 4
        dex: 2
        con: 3
        int: -1
        wis: 1
        cha: 0
        items: a plain rope
        armorClass: 21
        saveCon: 13
        saveDex: 10
        saveWis: 8
        saveNote: a bonus against fear
        hitPoints: 60
        immunities: [ { type: poison } ]
        weaknesses: [ { type: fire, value: 5 } ]
        resistances: [ { type: cold, value: 5, exception: silver } ]
        speeds: [ { type: land, value: 25 }, { type: swim, value: 20 } ]
        strikes:
          - { name: Jaws, bonus: 14, range: melee, damage: 2d8+6 piercing, traits: [agile, reach-10], riders: [Test grab] }
          - { name: Thrown stone, bonus: 11, range: ranged, damage: 1d6+4 bludgeoning, traits: [range-30] }
        abilities:
          - { name: Keen nose, band: interaction, description: It smells hidden things. }
          - { name: Shrug off, band: defense, actions: reaction, traits: [concentrate], description: It takes less damage. }
          - { name: Test grab, actions: one, description: It holds the target. }
          - { name: Wide sweep, band: offense, actions: one-three, description: It sweeps around. }
        spellcasting:
          - tradition: primal
            kind: innate
            dc: 22
            attack: 14
            ranks:
              - { rank: 1, cantrips: true, spells: [test-light] }
              - { rank: 2, spells: [test-bolt, { spell: Unlisted spell, uses: 2 }] }
        """;

    /// <summary>A creature as a pack would hold it: the YAML read the way the loader reads it, then normalized.</summary>
    private static ContentEntry Creature(string yaml, string id = "test-hunter", string name = "Test hunter")
    {
        var raw = new DeserializerBuilder().Build().Deserialize<Dictionary<string, object>>(yaml);
        var properties = (Dictionary<string, object>)YamlValues.Normalize(raw)!;
        return new ContentEntry { Id = id, Name = name, Type = "creature", SystemId = SystemId, PackId = "test-pack", Properties = properties };
    }

    private static ContentEntry Minimal() => Creature("level: 1\narmorClass: 15\nhitPoints: 12\n", "test-minimal", "Test minimal creature");

    private IRenderedComponent<CreatureCard> Card(ContentEntry entry, IReadOnlyList<PrintedNumber>? printed = null) =>
        Render<CreatureCard>(p => p.Add(x => x.Entry, entry).Add(x => x.Definition, Degrees).Add(x => x.Printed, printed));

    /// <summary>An element's text with its runs of white space made one space, and no space before a comma or semicolon (the markup's line breaks).</summary>
    private static string Text(AngleSharp.Dom.IElement element) =>
        string.Join(" ", element.TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Replace(" ,", ",").Replace(" ;", ";");

    [Fact]
    public void CanShow_NeedsACreatureOfAModifierSystem_WithLevelArmorClassAndHitPoints()
    {
        Assert.True(CreatureCard.CanShow(Minimal(), Degrees));
        Assert.False(CreatureCard.CanShow(Creature("armorClass: 15\nhitPoints: 12\n"), Degrees));
        Assert.False(CreatureCard.CanShow(Creature("level: 1\nhitPoints: 12\n"), Degrees));
        Assert.False(CreatureCard.CanShow(Minimal(), null));
        // A system whose attributes are scores keeps its own cards.
        Assert.False(CreatureCard.CanShow(Minimal(), Srd));
        var monster = Minimal();
        monster.Type = "monster";
        Assert.False(CreatureCard.CanShow(monster, Degrees));
    }

    [Fact]
    public void AFullCreature_ShowsEveryPart_InTheStatBlocksOrder()
    {
        var cut = Card(Creature(FullYaml));

        cut.WaitForAssertion(() => Assert.NotNull(cut.Find(Id("creature-card"))), Wait);
        var level = Text(cut.Find(Id("creature-level")));
        Assert.Contains("Test hunter", level);
        Assert.Contains("Level 4", level);

        var chips = cut.FindAll($"{Id("creature-traits")} li");
        Assert.Equal(new[] { "uncommon", "medium", "beast" }, chips.Select(c => c.GetAttribute("data-trait")));
        Assert.Equal("Beast", chips[2].TextContent.Trim());
        Assert.Equal("/library/four-degrees/trait/beast", chips[2].QuerySelector("a")!.GetAttribute("href"));

        Assert.Equal("+11; low-light vision", Text(cut.Find(Id("creature-perception"))));
        Assert.Equal("Athletics +12, Lore (river trade) +9 (only by day)", Text(cut.Find(Id("creature-skills"))));

        // Signed modifiers, named by the system's abbreviations, and no score.
        var modifiers = cut.Find(Id("creature-modifiers"));
        Assert.Equal(new[] { "STR", "DEX", "CON", "INT", "WIS", "CHA" }, modifiers.QuerySelectorAll("th").Select(th => th.TextContent.Trim()));
        Assert.Equal(new[] { "+4", "+2", "+3", "−1", "+1", "+0" }, modifiers.QuerySelectorAll("td").Select(td => td.TextContent.Trim()));

        Assert.Equal("Items a plain rope", Text(cut.Find(Id("creature-items"))));
        Assert.Equal("21", Text(cut.Find(Id("creature-armorClass"))));
        Assert.Equal("+13", Text(cut.Find(Id("creature-saveCon"))));
        Assert.Equal("+10", Text(cut.Find(Id("creature-saveDex"))));
        Assert.Equal("+8", Text(cut.Find(Id("creature-saveWis"))));
        Assert.Equal("a bonus against fear", Text(cut.Find(Id("creature-save-note"))));
        Assert.Equal("60", Text(cut.Find(Id("creature-hp"))));
        Assert.Equal("poison", Text(cut.Find(Id("creature-immunities"))));
        Assert.Equal("fire 5", Text(cut.Find(Id("creature-weaknesses"))));
        Assert.Equal("cold 5 (except silver)", Text(cut.Find(Id("creature-resistances"))));
        Assert.Equal("25 feet, swim 20 feet", Text(cut.Find(Id("creature-speeds"))));

        // The parts come in the stat block's order.
        var order = new[] { "creature-level", "creature-traits", "creature-perception", "creature-modifiers", "creature-items", "creature-defenses", "creature-hp", "creature-speeds",
            "creature-band-interaction", "creature-band-defense", "creature-band-offense", "creature-strikes", "creature-spellcasting" };
        var positions = order.Select(testId => cut.Markup.IndexOf($"data-testid=\"{testId}\"", StringComparison.Ordinal)).ToList();
        Assert.All(positions, p => Assert.True(p >= 0));
        Assert.Equal(positions.OrderBy(p => p), positions);
    }

    [Fact]
    public void AMinimalCreature_ShowsOnlyWhatItHas()
    {
        var cut = Card(Minimal());

        cut.WaitForAssertion(() => Assert.Equal("15", Text(cut.Find(Id("creature-armorClass")))), Wait);
        Assert.Equal("12", Text(cut.Find(Id("creature-hp"))));
        foreach (var part in new[] { "creature-traits", "creature-perception", "creature-languages", "creature-skills", "creature-modifiers", "creature-items", "creature-saveCon",
                     "creature-save-note", "creature-immunities", "creature-speeds", "creature-band-interaction", "creature-band-defense", "creature-band-offense", "creature-strikes", "creature-spellcasting" })
        {
            Assert.Empty(cut.FindAll(Id(part)));
        }
    }

    [Fact]
    public void EachBand_IsAHeading_AndAnAbilityWithNoBandIsOffensive_WithItsActionIconSaidInWords()
    {
        var cut = Card(Creature(FullYaml));

        cut.WaitForAssertion(() => Assert.Equal(3, cut.FindAll("section.ref-band[data-testid^='creature-band-']").Count), Wait);
        foreach (var (band, heading, names) in new[]
                 {
                     ("interaction", "Interaction abilities", new[] { "Keen nose" }),
                     ("defense", "Defensive abilities", new[] { "Shrug off" }),
                     ("offense", "Offensive abilities", new[] { "Test grab", "Wide sweep" })
                 })
        {
            var section = cut.Find(Id($"creature-band-{band}"));
            var h3 = section.QuerySelector("h3")!;
            Assert.Equal(heading, h3.TextContent.Trim());
            Assert.Equal(h3.Id, section.GetAttribute("aria-labelledby"));
            Assert.Equal(names, section.QuerySelectorAll("[data-testid=creature-ability] strong").Select(s => s.TextContent.Trim()));
        }

        // Each icon is hidden from a screen reader and said in words beside it.
        var defense = cut.Find(Id("creature-band-defense"));
        Assert.Equal("true", defense.QuerySelector(".action-glyph")!.GetAttribute("aria-hidden"));
        Assert.Equal("Reaction", defense.QuerySelector(".visually-hidden")!.TextContent.Trim());
        // The icon and its words sit together: a reader sees the icon, a screen reader says the words.
        Assert.Equal("Shrug off ⟲Reaction (concentrate) It takes less damage.", Text(defense.QuerySelector("[data-testid=creature-ability]")!));
        var offense = cut.Find(Id("creature-band-offense"));
        Assert.Equal(new[] { "One action", "1 to 3 actions" }, offense.QuerySelectorAll(".visually-hidden").Select(s => s.TextContent.Trim()));
        // Two cards on one page do not share heading ids.
        var other = Card(Creature(FullYaml));
        other.WaitForAssertion(() => Assert.NotEqual(h3Id(cut), h3Id(other)), Wait);

        static string h3Id(IRenderedComponent<CreatureCard> card) => card.Find($"{Id("creature-band-offense")} h3").Id!;
    }

    [Fact]
    public void AStrike_ShowsItsRangeBonusTraitsDamageAndRiders()
    {
        var cut = Card(Creature(FullYaml));

        cut.WaitForAssertion(() => Assert.Equal(2, cut.FindAll(Id("creature-strike")).Count), Wait);
        var strikes = cut.FindAll(Id("creature-strike"));
        var jaws = Text(strikes[0]);
        // A trait with no trait entry reads in words.
        Assert.Contains("Melee Jaws +14 (agile, reach 10)", jaws);
        Assert.Equal("Damage 2d8+6 piercing plus Test grab", Text(strikes[0].QuerySelector(Id("creature-strike-damage"))!).TrimStart(',', ' '));
        Assert.Equal("true", strikes[0].QuerySelector(".action-glyph")!.GetAttribute("aria-hidden"));
        Assert.Contains("Ranged", Text(strikes[1]));
        Assert.Contains("+11", Text(strikes[1]));
        Assert.Contains("(range 30)", Text(strikes[1]));
        Assert.Equal("Damage 1d6+4 bludgeoning", Text(strikes[1].QuerySelector(Id("creature-strike-damage"))!).TrimStart(',', ' '));
    }

    [Fact]
    public void Spellcasting_LinksASpellThePackHas_AndShowsAnUnlinkedNameAsText()
    {
        var cut = Card(Creature(FullYaml));

        cut.WaitForAssertion(() => Assert.NotNull(cut.Find(Id("creature-spellcasting"))), Wait);
        var entry = cut.Find(Id("creature-spell-entry"));
        Assert.Contains("primal innate spells DC 22, attack +14", Text(entry));

        var ranks = cut.FindAll(Id("creature-spell-rank"));
        Assert.Equal(2, ranks.Count);
        // Highest rank first, as the stat block lists them.
        Assert.StartsWith("Rank 2", Text(ranks[0]));
        Assert.StartsWith("Cantrips (rank 1)", Text(ranks[1]));

        var links = cut.FindAll(Id("creature-spell-link"));
        Assert.Equal(new[] { "Test bolt", "Test light" }, links.Select(a => a.TextContent.Trim()));
        Assert.Equal("/library/four-degrees/spell/test-bolt", links[0].GetAttribute("href"));
        var unlinked = Assert.Single(cut.FindAll(Id("creature-spell-text")));
        Assert.Equal("Unlisted spell", unlinked.TextContent.Trim());
        Assert.Contains("Unlisted spell ×2", Text(ranks[0]));
    }

    [Fact]
    public void Languages_AreTheLinkedEntriesNames_AndAnIdThePackLacksStaysText()
    {
        var cut = Card(Creature(FullYaml));

        cut.WaitForAssertion(() => Assert.NotNull(cut.Find(Id("creature-languages"))), Wait);
        var languages = cut.Find(Id("creature-languages"));
        var link = Assert.Single(languages.QuerySelectorAll("a"));
        Assert.Equal("First test language", link.TextContent.Trim());
        Assert.Equal("/library/four-degrees/language/test-language-a", link.GetAttribute("href"));
        Assert.Equal("First test language, test-language-unshipped", Text(languages));
    }

    [Fact]
    public void AtTheTable_TheNumbersAreTheOnesAfterConditions_WithThePrintedOneAsTitle()
    {
        var printed = new List<PrintedNumber>
        {
            new("armorClass", "Armor Class", "armorClass", 21, 19, Array.Empty<RollBonus>(), Array.Empty<RollDice>()),
            new("strikes.0", "Jaws", "attack", 14, 12, Array.Empty<RollBonus>(), Array.Empty<RollDice>()),
            new("printedSkills.0", "Athletics", "check.skill.athletics", 12, 10, Array.Empty<RollBonus>(), Array.Empty<RollDice>())
        };
        var cut = Card(Creature(FullYaml), printed);

        // The printed number is visible text too, for a screen reader and a phone, not only a title.
        cut.WaitForAssertion(() => Assert.Equal("19 (printed 21)", Text(cut.Find(Id("creature-armorClass")))), Wait);
        Assert.Equal("Printed 21; changed by conditions", cut.Find($"{Id("creature-armorClass")} bdi").GetAttribute("title"));
        Assert.Contains("+12 (printed +14)", Text(cut.FindAll(Id("creature-strike"))[0]));
        Assert.StartsWith("Athletics +10 (printed +12)", Text(cut.Find(Id("creature-skills"))));
        // A number no condition touched has no title.
        Assert.Null(cut.Find($"{Id("creature-saveCon")} bdi").GetAttribute("title"));
    }

    [Theory]
    [InlineData("en", "Armor Class", "Offensive abilities", "Level 4", "swim")]
    [InlineData("ru", "Класс брони", "Способности: нападение", "Уровень 4", "плавание")]
    [InlineData("he", "דרגת שריון", "יכולות: התקפה", "רמה 4", "שחייה")]
    public void TheLabels_AreInTheReadersLanguage(string culture, string armorClass, string offense, string level, string swim)
    {
        Services.AddSingleton(Localizer.For(culture));
        var cut = Card(Creature(FullYaml));

        cut.WaitForAssertion(() => Assert.Equal(offense, cut.Find($"{Id("creature-band-offense")} h3").TextContent.Trim()), Wait);
        Assert.Equal(armorClass, cut.Find(Id("creature-defenses")).QuerySelector("dt")!.TextContent.Trim());
        Assert.Contains(level, Text(cut.Find(Id("creature-level"))));
        Assert.Contains(swim, Text(cut.Find(Id("creature-speeds"))));
        if (culture != "en") Assert.DoesNotMatch("[a-z]", cut.Find($"{Id("creature-spellcasting")} strong").TextContent);
    }

    [Fact]
    public async Task TheThreeHomebrewCreatures_RenderOnTheCard()
    {
        var packs = new ContentRegistry();
        await new YamlContentPackLoader(packs).LoadPackAsync(Path.Combine(TestPaths.ContentRoot, "systems", SystemId, "packs", "homebrew-core"), Degrees);
        var creatures = packs.GetEntries(SystemId, "creature").ToList();
        Assert.Equal(3, creatures.Count);

        foreach (var creature in creatures)
        {
            Assert.True(CreatureCard.CanShow(creature, Degrees), creature.Id);
            var cut = Card(creature);
            cut.WaitForAssertion(() => Assert.Equal(RefCard.Int(creature, "armorClass")!.Value.ToString(), Text(cut.Find(Id("creature-armorClass")))), Wait);
            Assert.Equal(RefCard.Rows(creature, "strikes").Count, cut.FindAll(Id("creature-strike")).Count);
            Assert.Equal(RefCard.Rows(creature, "abilities").Count, cut.FindAll($"{Id("creature-band-offense")} [data-testid=creature-ability]").Count);
            Assert.Equal(6, cut.FindAll($"{Id("creature-modifiers")} td").Count);
            // The homebrew keys the book's stat block lacks still show: the special DC (no sign) and the family.
            Assert.Equal(RefCard.Int(creature, "classDcValue")!.Value.ToString(), Text(cut.Find(Id("creature-classDcValue"))));
            Assert.Equal(RefCard.Text(creature, "family"), Text(cut.Find(Id("creature-family"))).TrimStart('·', ' '));
        }
    }

    /// <summary>
    /// MC-2d: a creature the importer wrote to the rules-creatures pack (the first whose abilities link a universal ability), loaded from the pack, renders on the card with its stat block; its abilities that name a universal ability link to
    /// that creature-ability entry. Nothing of the book's text is asserted, only the id and what the entry itself holds.
    /// </summary>
    [Fact]
    public async Task AnImportedCreature_LoadedByIdFromThePack_RendersOnTheCard_AndItsUniversalAbilitiesLink()
    {
        var packs = new ContentRegistry();
        var loader = new YamlContentPackLoader(packs);
        await loader.LoadPackAsync(Path.Combine(TestPaths.ContentRoot, "systems", SystemId, "packs", "rules-creatures"), Degrees);
        var creature = packs.GetEntries(SystemId, "creature").First(e => RefCard.Rows(e, "abilities").Any(r => RefCard.Cell(r, "ability") != null));
        foreach (var ability in packs.GetEntries(SystemId, "creature-ability"))
        {
            registry.RegisterEntry(ability, 0);
        }

        Assert.True(CreatureCard.CanShow(creature, Degrees));
        var cut = Card(creature);
        cut.WaitForAssertion(() => Assert.Equal(RefCard.Int(creature, "armorClass")!.Value.ToString(), Text(cut.Find(Id("creature-armorClass")))), Wait);
        Assert.Equal(RefCard.Int(creature, "hitPoints")!.Value.ToString(), Text(cut.Find(Id("creature-hp"))));
        Assert.Equal(6, cut.FindAll($"{Id("creature-modifiers")} td").Count);
        Assert.Equal(RefCard.Rows(creature, "strikes").Count, cut.FindAll(Id("creature-strike")).Count);
        var linked = RefCard.Rows(creature, "abilities").Select(r => RefCard.Cell(r, "ability")).OfType<string>().ToList();
        Assert.NotEmpty(linked);
        Assert.Equal(linked.Select(id => $"/library/{SystemId}/creature-ability/{id}"), cut.FindAll(Id("creature-ability-link")).Select(a => a.GetAttribute("href")));
    }

    [Fact]
    public void AnAbilityThatNamesAUniversalAbility_LinksToIt_AndOneThePacksLackStaysText()
    {
        Register("creature-ability", "test-universal", "Test universal");
        var cut = Card(Creature("""
            level: 1
            armorClass: 15
            hitPoints: 12
            abilities:
              - { name: Test universal, band: offense, ability: test-universal, description: It does the universal thing. }
              - { name: Test missing, band: offense, ability: test-unshipped, description: It does another thing. }
            """));

        cut.WaitForAssertion(() => Assert.Single(cut.FindAll(Id("creature-ability-link"))), Wait);
        Assert.Equal("/library/four-degrees/creature-ability/test-universal", cut.Find(Id("creature-ability-link")).GetAttribute("href"));
        Assert.Equal("Test universal", cut.Find(Id("creature-ability-link")).TextContent.Trim());
    }

    [Fact]
    public void TheLibrary_ShowsAFourDegreesCreatureOnTheCreatureCard_WithItsDescription_AndAnSrdMonsterOnTheMonsterCard()
    {
        var catalog = new TwoSystems();
        Services.AddSingleton<ISystemCatalog>(catalog);
        Services.AddSingleton(new CampaignLibrary(registry, null!, catalog));

        var creature = Minimal();
        creature.Description = "A plain test creature.";
        var library = Render<EntryDetail>(p => p.Add(x => x.Item, new LibraryItem(creature, null, null)).Add(x => x.Type, Degrees.EntityTypes.First(t => t.Type == "creature")));
        library.WaitForAssertion(() => Assert.NotNull(library.Find(Id("creature-card"))), Wait);
        Assert.Contains("A plain test creature.", library.Find(Id("creature-description")).TextContent);
        Assert.Empty(library.FindAll(Id("monster-card")));
        // The Library's title already names it, so the card does not.
        Assert.DoesNotContain("Test minimal creature", library.Find(Id("creature-level")).TextContent);

        var monster = new ContentEntry
        {
            Id = "test-monster", Name = "Test monster", Type = "monster", SystemId = "srd5e", PackId = "test-pack",
            Properties = new Dictionary<string, object>
            {
                ["armorClass"] = 12L, ["hitPoints"] = 9L, ["strength"] = 10L, ["level"] = 1L, ["immunities"] = new List<object> { "fire", "poison" },
                ["actions"] = new List<object> { new Dictionary<string, object> { ["name"] = "Bite", ["description"] = "A bite." } }
            }
        };
        var srd = Render<EntryDetail>(p => p.Add(x => x.Item, new LibraryItem(monster, null, null)).Add(x => x.Type, Srd.EntityTypes.First(t => t.Type == "monster")));
        srd.WaitForAssertion(() => Assert.NotNull(srd.Find(Id("monster-card"))), Wait);
        Assert.Empty(srd.FindAll(Id("creature-card")));
        Assert.Contains("fire, poison", srd.Find(Id("monster-card")).TextContent);
    }

    [Fact]
    public void InACampaignsLibrary_TheCardsLinksStayInThatLibrary()
    {
        var catalog = new TwoSystems();
        Services.AddSingleton<ISystemCatalog>(catalog);
        Services.AddSingleton(new CampaignLibrary(registry, null!, catalog));

        var cut = Render<EntryDetail>(p => p
            .Add(x => x.Item, new LibraryItem(Creature(FullYaml), null, null))
            .Add(x => x.Type, Degrees.EntityTypes.First(t => t.Type == "creature"))
            .Add(x => x.LibraryPath, "/campaigns/camp-1/library"));

        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll(Id("creature-spell-link"))), Wait);
        Assert.Equal("/campaigns/camp-1/library/spell/test-bolt", cut.FindAll(Id("creature-spell-link"))[0].GetAttribute("href"));
        Assert.Equal("/campaigns/camp-1/library/language/test-language-a", cut.Find($"{Id("creature-languages")} a").GetAttribute("href"));
        Assert.Equal("/campaigns/camp-1/library/trait/beast", cut.Find($"{Id("creature-traits")} a").GetAttribute("href"));
    }

    [Fact]
    public void ASecretBlockInAnAbility_IsLeftOutForAPlayer_AndShownToTheGM()
    {
        var entry = Minimal();
        entry.Properties["abilities"] = new List<object>
        {
            new Dictionary<string, object> { ["name"] = "Quiet trick", ["description"] = "It hides.\n\n:::secret\nOnly the GM knows this.\n:::\n" }
        };

        var player = Card(entry);
        player.WaitForAssertion(() => Assert.Contains("It hides.", player.Find(Id("creature-ability")).TextContent), Wait);
        Assert.DoesNotContain("Only the GM knows this.", player.Markup);
        Assert.DoesNotContain(":::", player.Markup);

        var gm = Render<CreatureCard>(p => p.Add(x => x.Entry, entry).Add(x => x.Definition, Degrees).Add(x => x.Dm, DmView.From(Localizer.For("en"))));
        gm.WaitForAssertion(() => Assert.Contains("Only the GM knows this.", gm.Find(Id("creature-ability")).TextContent), Wait);
        Assert.DoesNotContain(":::", gm.Markup);
    }

    [Fact]
    public void AtTheTable_TheCardShowsTheLiveSheetsRows_SoAnEditedStrikeMeetsItsOwnNumber()
    {
        Services.AddSingleton(new CampaignLibrary(registry, null!, null!));
        var engine = new SheetRuleEngine(Degrees, NullEntryResolver.Instance);
        var blueprint = Creature(FullYaml);
        // The GM replaced the creature's Strikes on the actor: one Strike, unlike the Library entry's two.
        var sheet = new Dictionary<string, object>(blueprint.Properties)
        {
            [SheetRuleEngine.MethodKey] = SheetRuleEngine.PrintedMethod,
            ["strikes"] = new List<object> { new Dictionary<string, object> { ["name"] = "Claw", ["bonus"] = 9L, ["range"] = "melee" } }
        };
        var state = new ActorStateSnapshot(new Dictionary<string, int> { ["condition_frightened"] = 1 }, Array.Empty<EffectSnapshot>());
        var printed = engine.Printed(state.LiveView(Degrees, sheet));
        var claw = printed.Single(n => n.Key == "strikes.0");
        Assert.True(claw.Total < 9);
        Assert.Contains(printed, n => n.Key == "printedSkills.0");

        var cut = Render<TableCard>(p => p
            .Add(x => x.Campaign, new CampaignDocument { Id = "camp-1", SystemId = SystemId })
            .Add(x => x.Actor, new ActorDocument { Id = "hunter-1", Name = "Hunter at the table", Sheet = sheet })
            .Add(x => x.State, state)
            .Add(x => x.Definition, Degrees)
            .Add(x => x.Printed, printed)
            .Add(x => x.Engine, engine)
            .Add(x => x.Blueprint, blueprint)
            .Add(x => x.Full, true)
            .Add(x => x.Expanded, true)
            .Add(x => x.IsDm, true));

        // The body is there (the toggle shows), with the creature card and not the srd5e one.
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find(Id("creature-card"))), Wait);
        Assert.NotNull(cut.Find(Id("table-card-toggle")));
        Assert.Empty(cut.FindAll(Id("monster-card")));
        // The card's headings sit under the table card's name (an h4).
        Assert.NotNull(cut.Find($"{Id("creature-band-offense")} h5"));

        var strike = Assert.Single(cut.FindAll(Id("creature-strike")));
        Assert.Contains("Claw", strike.TextContent);
        Assert.DoesNotContain("Jaws", strike.TextContent);
        Assert.Contains($"+{claw.Total} (printed +9)", Text(strike));

        // Links stay in the campaign's Library.
        Assert.Equal("/campaigns/camp-1/library/spell/test-bolt", cut.FindAll(Id("creature-spell-link"))[0].GetAttribute("href"));

        // The printed skills stay on the stat block, not as chips in the stats line.
        Assert.DoesNotContain("Athletics", cut.Find("[data-testid='table-card-stats']").TextContent);
        Assert.Contains("Athletics", cut.Find(Id("creature-skills")).TextContent);
    }

    private sealed class TwoSystems : ISystemCatalog
    {
        private readonly Dictionary<string, SystemDefinition> systems = new(StringComparer.Ordinal) { [SystemId] = Degrees, ["srd5e"] = Srd };

        public bool IsLoaded => true;
        public IReadOnlySet<string> LoadedSystemIds => systems.Keys.ToHashSet();
        public IEnumerable<SystemSummary> Systems => [];
        public string GetDisplayName(string systemId) => systems.TryGetValue(systemId, out var s) ? s.Name : systemId;
        public SystemDefinition? GetDefinition(string systemId) => systems.GetValueOrDefault(systemId);
        public IEnumerable<UISchema> GetUISchemas(string systemId) => [];
    }

    // ---- Rolling from the stat block ----

    private IRenderedComponent<CreatureCard> Rollable(List<ActionRoll> rolled, string? turn = null) =>
        Render<CreatureCard>(p => p.Add(x => x.Entry, Creature(FullYaml)).Add(x => x.Definition, Degrees).Add(x => x.TurnKey, turn)
            .Add(x => x.OnRoll, Microsoft.AspNetCore.Components.EventCallback.Factory.Create<ActionRoll>(this, r => rolled.Add(r))));

    [Fact]
    public void WithNowhereToRoll_TheCardHasNoRollButtons()
    {
        var cut = Card(Creature(FullYaml));
        Assert.Empty(cut.FindAll(Id("creature-rolls")));
        Assert.Empty(cut.FindAll(Id("creature-strike-rolls")));
    }

    [Fact]
    public void PerceptionAndTheSaves_RollThePrintedNumbers()
    {
        var rolled = new List<ActionRoll>();
        var cut = Rollable(rolled);

        foreach (var key in new[] { "perceptionBonus", "saveCon", "saveDex", "saveWis" }) cut.Find(Id($"creature-roll-{key}")).Click();

        Assert.Equal(new int?[] { 11, 13, 10, 8 }, rolled.Select(r => r.CheckBonus));
        Assert.Equal(new[] { null, "con", "dex", "wis" }, rolled.Select(r => r.Key));
        Assert.Contains("Fortitude", cut.Find(Id("creature-roll-saveCon")).TextContent);
    }

    [Fact]
    public void AStrike_RollsItsAttackWithTheMultipleAttackPenalty_AndItsDamage()
    {
        var rolled = new List<ActionRoll>();
        var cut = Rollable(rolled);
        AngleSharp.Dom.IElement Button(int strike, int at) => cut.FindAll(Id("creature-strike-rolls"))[strike].QuerySelectorAll("button")[at];

        Button(0, 0).Click();
        cut.InvokeAsync(() => cut.FindComponent<AttackControls>().Instance.NumberChanged.InvokeAsync(2));
        Button(0, 0).Click();
        Button(1, 0).Click();
        Button(0, 1).Click();

        // Jaws are agile (-4 on the second attack), the stone is not (-5).
        Assert.Equal(new int?[] { 14, 10, 6, null }, rolled.Select(r => r.CheckBonus));
        Assert.Equal("2d8+6", rolled[3].Expression);
        Assert.Equal(RollKind.Damage, rolled[3].Kind);
    }
}
