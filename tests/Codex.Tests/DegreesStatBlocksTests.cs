using Codex.ContentImport.Degrees;

namespace Codex.Tests;

/// <summary>
/// The <c>statblocks</c> parser over an invented stat block (every name, number and sentence is made up): the title line, trait line, each labelled line, the abilities' bands, a Strike, spellcasting,
/// the creature's own paragraph and the name from the plain half of its heading; sidebars and lore read past; shapes it does not know fail; and the resolution against the shipped entries (the language
/// filter, the trait check, the spell ids).
/// </summary>
public class DegreesStatBlocksTests
{
    private const double Main = 243;

    private static (string Text, LineInfo Info) L(string text, string label = "", List<string>? bold = null) => (text, new LineInfo(Main, 550, label, null, bold));

    private static Block B(string role, double top, int column, params (string Text, LineInfo Info)[] lines) =>
        new(1, column, role, column == 1 ? Main : 60, 0, column == 1 ? 550 : 230, top, lines.Select(l => l.Text).ToList(), lines.Select(l => l.Info).ToList());

    private static Block Plain(string role, double top, int column, params string[] lines) => B(role, top, column, lines.Select(l => L(l)).ToArray());

    private static readonly List<SpineNode> Spine = new() { new(0, "Book", new[] { "Book" }, 1, 1, false), new(1, "A", new[] { "Book", "A" }, 1, 1, false) };

    private static (string Text, LineInfo Info)[] StatLines(string modifiers = "Str +1, Dex +4, Con +2, Int –1, Wis +0, Cha +3", bool acFirst = false)
    {
        var lines = new List<(string, LineInfo)>
        {
            L("Perception +9; darkvision", "Perception"),
            L("Languages Common, Glimtongue; mute", "Languages"),
            L("Skills Acrobatics +10, Ember Lore +6", "Skills"),
            L(modifiers, "Str"),
            L("Items lantern", "Items"),
            L("Warm Glow (aura) 10 feet. Creatures nearby feel", "Warm Glow"),
            L("warm."),
            L("AC 19; Fort +8, Ref +11, Will +7", "AC"),
            L("HP 40; Immunities fire; Weaknesses cold 5", "HP"),
            L("Flicker [reaction] Trigger A foe hits the wisp; Effect The wisp blinks.", "Flicker", new List<string> { "Trigger", "Effect" }),
            L("Speed 20 feet, fly 40 feet", "Speed"),
            L("Melee [one-action] spark +12 (agile, reach 10 feet), Damage 1d8+3 fire plus Grab", "Melee"),
            L("Arcane Innate Spells DC 20, attack +12; 2nd zap bolt (×2); Cantrips", "Arcane Innate Spells"),
            L("(2nd) twinkle"),
            L("Burst [two-actions] (fire) The wisp bursts.", "Burst"),
        };
        if (acFirst)
        {
            (lines[3], lines[7]) = (lines[7], lines[3]);
        }

        return lines.ToArray();
    }

    private static List<Block> Book((string Text, LineInfo Info)[] stat) => new()
    {
        Plain("section", 720, 1, "Glimmerkin"),
        Plain("rules", 700, 1, "Glimmerkin drift about in warm places."),
        Plain("block-header", 690, 0, "WISP WATCHING"),
        Plain("body", 680, 0, "Watchers of wisps say they glow."),
        Plain("entry-header", 600, 1, "Fizzle Wisp (Sparkling)"),
        Plain("rules", 590, 1, "A small spark of a creature that hums."),
        Plain("block-header", 560, 1, "SPARKLING CREATURE 3"),
        Plain("tag", 545, 1, "SMALL ELEMENTAL FIRE"),
        B("body", 535, 1, stat),
        Plain("body", 100, 1, "SPARKLING"),
    };

    private static (List<ParsedEntry> Parsed, List<Block> Blocks, List<TakenRange> Ranges) Run(List<Block> blocks, string extra = "")
    {
        var book = new BlocksResult(blocks, 0, 0, 0, new Dictionary<string, int>(), new List<int>(), new List<Block>(), new List<int>());
        var ranges = TakeStage.Resolve(Spine, book, TakeList.Parse($"rows:\n  - {{ chapter: c, book: mc, parser: statblocks, target: creature, approved: true, {extra}paths: [[\"Book\", \"A\"]] }}\n").Rows);
        return (EntriesStage.Run(book, ranges, "mc", null, Spine), blocks, ranges);
    }

    private static string Raw(ParsedEntry e, string key) => Assert.Single(e.Raw, r => r.Label == key).Text;

    [Fact]
    public void AStatBlock_FillsEveryPart_AndTakesThePlainHalfOfItsHeading()
    {
        var (parsed, blocks, ranges) = Run(Book(StatLines()));

        var wisp = Assert.Single(parsed);
        Assert.Equal("creature", wisp.Type);
        Assert.Equal("Fizzle Wisp", wisp.Name);
        Assert.Equal("mc > Book > A", wisp.Source);
        Assert.Equal(3, wisp.Level);
        Assert.Equal(new[] { "small", "elemental", "fire" }, wisp.Traits);
        Assert.Equal("9", Raw(wisp, "perceptionBonus"));
        Assert.Equal("19", Raw(wisp, "armorClass"));
        Assert.Equal("40", Raw(wisp, "hitPoints"));
        Assert.Equal(new[] { "8", "11", "7" }, new[] { Raw(wisp, "saveCon"), Raw(wisp, "saveDex"), Raw(wisp, "saveWis") });
        Assert.Equal(new[] { "1", "4", "2", "-1", "0", "3" }, new[] { "str", "dex", "con", "int", "wis", "cha" }.Select(k => Raw(wisp, k)));
        Assert.Contains("{ skill: \"acrobatics\", bonus: 10 }", Raw(wisp, "printedSkills"));
        Assert.Contains("{ skill: \"lore:ember\", bonus: 6 }", Raw(wisp, "printedSkills"));
        Assert.Contains("{ type: \"fire\" }", Raw(wisp, "immunities"));
        Assert.Contains("{ type: \"cold\", value: 5 }", Raw(wisp, "weaknesses"));
        Assert.Contains("{ type: land, value: 20 }", Raw(wisp, "speeds"));
        Assert.Contains("{ type: fly, value: 40 }", Raw(wisp, "speeds"));
        Assert.Contains("{ name: \"spark\", bonus: 12, range: melee, damage: \"1d8+3 fire\", traits: [\"agile\", \"reach-10\"], riders: [\"Grab\"] }", Raw(wisp, "strikes"));
        Assert.Equal(new[] { ("family", "Glimmerkin"), ("senses", "darkvision"), ("items", "lantern") }, wisp.Extracted.Select(x => (x.Label, x.Text)).ToArray());

        // The abilities' bands follow where they stand; the icon and the traits are the ability's fields, its labels start parts.
        Assert.Equal(new[] { ("Warm Glow", "interaction", (string?)null), ("Flicker", "defense", "reaction"), ("Burst", "offense", "two") }, wisp.Features.Select(f => (f.Name, f.Band!, f.Actions)).ToArray());
        Assert.Equal(new[] { "fire" }, wisp.Features[2].Traits);
        Assert.Equal(new[] { "Trigger", "Effect" }, wisp.Features[1].Parts.Select(p => p.Label));

        Assert.Equal(new[] { "Common", "Glimtongue" }, wisp.Creature!.Languages);
        Assert.Equal(1, wisp.Creature.LanguageNotes);
        var casting = Assert.Single(wisp.Creature.Spellcasting);
        Assert.Equal(("arcane", "innate", 20, 12), (casting.Tradition, casting.Kind, casting.Dc!.Value, casting.Attack!.Value));
        Assert.Equal(new[] { (2, false, "zap bolt", (int?)2), (2, true, "twinkle", null) }, casting.Ranks.Select(r => (r.Rank, r.Cantrips, r.Spells[0].Name, r.Spells[0].Uses)).ToArray());

        Assert.Equal("A small spark of a creature that hums.", Assert.Single(wisp.Paragraphs));

        // The family's lore, the sidebar and the picture's label are read past (left-out text for the denylist).
        var scan = EntriesStage.ScanStatBlocks(ranges[0].BlocksIn(new BlocksResult(blocks, 0, 0, 0, new Dictionary<string, int>(), new List<int>())));
        Assert.Equal((1, 1, 1, 1), (scan.Families, scan.Headings, scan.Sidebars, scan.ArtLabels));
        Assert.Equal(4, scan.ReadPast.Count);
    }

    /// <summary>
    /// The repairs of lines the page set otherwise: an ability whose icon is text and has no bold name, an affliction whose labels are bold runs and wrap to the next line (kept as labelled
    /// parts of its ability, never new abilities), and a running page header at a line's end (taken off).
    /// </summary>
    [Fact]
    public void AGlyphHeader_AnAffliction_AndARunningHeader_AreRepaired()
    {
        EntriesStage.TakeRepairs();
        var lines = StatLines().ToList();
        lines[10] = L("Speed 20 feet, fly 40 feet GLIMMERKIN", "Speed");
        lines.Add(L("Zap Dash [1 action] The wisp darts 10 feet."));
        lines.Add(L("Ember Pox (disease) Saving Throw DC 18 Fortitude; Onset 1 day; Stage 1 sickened 1 (1 day);", "Ember Pox", new List<string> { "Saving Throw", "Onset", "Stage 1" }));
        lines.Add(L("Stage 2 sickened 2 (1 day)", "Stage 2", new List<string> { "Stage 2" }));

        var wisp = Assert.Single(Run(Book(lines.ToArray())).Parsed);
        var repairs = EntriesStage.TakeRepairs();

        Assert.Equal(new[] { "Warm Glow", "Flicker", "Burst", "Zap Dash", "Ember Pox" }, wisp.Features.Select(f => f.Name));
        Assert.Equal("one", wisp.Features[3].Actions);
        var pox = wisp.Features[4];
        Assert.Equal(new[] { "disease" }, pox.Traits);
        Assert.Equal(new[] { "Saving Throw", "Onset", "Stage 1", "Stage 2" }, pox.Parts.Select(p => p.Label));
        Assert.Equal("sickened 2 (1 day)", pox.Parts[3].Text);
        Assert.Contains("{ type: fly, value: 40 }", Raw(wisp, "speeds"));
        Assert.Equal(1, repairs.GetValueOrDefault("running page header taken off a stat line"));
        Assert.Equal(1, repairs.GetValueOrDefault("ability header with its icon as text"));
    }

    /// <summary>An affliction run together in one unlabelled part is cut into its labelled parts; a lead label and a trait list the bold runs missed are read too.</summary>
    [Fact]
    public void AbilityParts_CutAnAffliction_AndReadALeadLabelAndATraitList()
    {
        var traits = new List<string>();
        var parts = EntriesStage.AbilityParts(new List<LabelledText> { new("", "Saving Throw DC 18 Fortitude; Maximum Duration 4 rounds; Stage 1 2d6 fire damage (1 round); Stage 2 3d6 fire damage (1 round)") }, traits);
        Assert.Equal(new[] { ("Saving Throw", "DC 18 Fortitude"), ("Maximum Duration", "4 rounds"), ("Stage 1", "2d6 fire damage (1 round)"), ("Stage 2", "3d6 fire damage (1 round)") },
            parts.Select(p => (p.Label, p.Text)).ToArray());

        var lead = EntriesStage.AbilityParts(new List<LabelledText> { new("", "(fire, mental) Trigger A foe glows") }, traits);
        Assert.Equal(new[] { "fire", "mental" }, traits);
        Assert.Equal(("Trigger", "A foe glows"), (lead[0].Label, lead[0].Text));

        // A text that only mentions a stage, with no saving throw, stays one part.
        Assert.Single(EntriesStage.AbilityParts(new List<LabelledText> { new("", "The wisp moves to stage 2 of its glow.") }, new List<string>()));
    }

    /// <summary>A pointer to a page or a sidebar of the book goes, as a whole parenthetical or as one part of it; each is counted for the row's pin.</summary>
    [Theory]
    [InlineData("The wisp glows (page 12).", "The wisp glows.")]
    [InlineData("The wisp glows (see sidebar on page 12).", "The wisp glows.")]
    [InlineData("The wisp glows (see sidebar).", "The wisp glows.")]
    [InlineData("A lantern (6 doses, page 12) hangs.", "A lantern (6 doses) hangs.")]
    [InlineData("A lantern (page 12; lit by fire) hangs.", "A lantern (lit by fire) hangs.")]
    public void APagePointer_IsTakenOut(string text, string expected) => Assert.Equal(expected, EntriesStage.DropBookRefs(text));

    [Fact]
    public void FiveModifiers_FailTheRun()
    {
        var ex = Assert.Throws<DegreesException>(() => Run(Book(StatLines("Str +1, Dex +4, Con +2, Int –1, Wis +0"))));
        Assert.Contains("not six", ex.Message);
    }

    [Fact]
    public void LabelledLinesOutOfTheBooksOrder_FailTheRun()
    {
        var ex = Assert.Throws<DegreesException>(() => Run(Book(StatLines(acFirst: true))));
        Assert.Contains("order", ex.Message);
    }

    [Fact]
    public void ABodyBlockOutsideAnyStatBlock_FailsTheRun()
    {
        var blocks = new List<Block> { Plain("section", 720, 1, "Glimmerkin"), Plain("body", 700, 1, "Loose lines with no title above them.") };
        var ex = Assert.Throws<DegreesException>(() => Run(blocks));
        Assert.Contains("shape the parser does not know", ex.Message);
    }

    [Theory]
    [InlineData("Fizzle Wisp (Sparkling)", "SPARKLING", "Fizzle Wisp")]
    [InlineData("Sparkling (Fizzle Wisp)", "SPARKLING", "Fizzle Wisp")]
    [InlineData("Ember Imp", "EMBER IMP", "Ember Imp")]
    [InlineData(null, "EMBER IMP", "Ember Imp")]
    public void TheNameIsThePlainHalfOfAHeadingThatNamesTheCreatureTwice(string? heading, string title, string expected) =>
        Assert.Equal(expected, EntriesStage.StatBlockName(new StatBlockUnit { Heading = heading, TitleName = title, Title = Plain("block-header", 0, 1, title + " CREATURE 1") }));

    [Fact]
    public void Resolution_KeepsOnlyShippedLanguages_LinksSpellsById_AndRepeatsSizeAndRarity()
    {
        var (parsed, _, _) = Run(Book(StatLines()));
        var other = new Dictionary<string, List<OtherPackEntry>>
        {
            ["common"] = new() { new("languages", "") },
            ["zap-bolt"] = new() { new("spells", "") },
            ["small"] = new() { new("traits", "") },
            ["elemental"] = new() { new("traits", "") },
            ["fire"] = new() { new("traits", "") },
            ["grab"] = new() { new("creature-abilities", "") },
        };

        var counts = ImportPipeline.ResolveCreatures(parsed, other)!;

        var wisp = parsed.Single();
        Assert.Equal("[common]", Raw(wisp, "languages"));
        Assert.Equal("small", Raw(wisp, "size"));
        Assert.DoesNotContain(wisp.Raw, r => r.Label == "rarity");
        Assert.Contains("{ spell: zap-bolt, uses: 2 }", Raw(wisp, "spellcasting"));
        Assert.Contains("\"twinkle\"", Raw(wisp, "spellcasting"));
        Assert.Equal((1, 1, 1, 1, 1, 1, 1, 1), (counts.StatBlocks, counts.LanguagesKept, counts.LanguagesFiltered, counts.LanguageNotes, counts.SpellsLinked, counts.SpellsText, counts.Strikes, counts.WithDescription));
        Assert.Equal((1, 1, 1), (counts.Interaction, counts.Defense, counts.Offense));
    }

    [Fact]
    public void ALanguageWhoseIdTookItsTypeAsASuffix_IsKept()
    {
        var (parsed, _, _) = Run(Book(StatLines()));
        var other = Traits("small", "elemental", "fire");
        other["glimtongue-language"] = new() { new("languages", "") };

        var counts = ImportPipeline.ResolveCreatures(parsed, other)!;

        Assert.Equal("[glimtongue-language]", Raw(parsed.Single(), "languages"));
        Assert.Equal((1, 1), (counts.LanguagesKept, counts.LanguagesFiltered));
    }

    [Fact]
    public void ADropRowOnATraitACreatureUses_TakesTheTraitOffTheCreatureAfterRedaction()
    {
        // The trait comes from a glossary row of the same run; a drop row takes it out after the creature was resolved against it. MC-2d: the creature keeps its stat block
        // and loses the key (the drop rule: a trait that does not ship is no link), and the run counts it.
        var spine = new List<SpineNode>
        {
            new(0, "Book", new[] { "Book" }, 1, 2, false), new(1, "A", new[] { "Book", "A" }, 1, 1, false), new(1, "Traits", new[] { "Book", "Traits" }, 2, 2, false),
        };
        var blocks = Book(StatLines());
        blocks.Add(new Block(2, 0, "section", 60, 0, 200, 740, new List<string> { "Traits" }));
        blocks.Add(new Block(2, 0, "body", 60, 0, 300, 700, new List<string> { "elemental Of the elements." }, new List<LineInfo> { new(60, 299, "elemental", null, null) }));
        var book = new BlocksResult(blocks, 0, 0, 0, new Dictionary<string, int>(), new List<int>(), new List<Block>(), new List<int>());
        var rows = TakeList.Parse("rows:\n  - { chapter: c, book: mc, parser: statblocks, target: creature, approved: true, paths: [[\"Book\", \"A\"]] }\n" +
            "  - { chapter: t, book: mc, parser: terms, target: trait, approved: true, paths: [[\"Book\", \"Traits\"]] }\n").Rows;
        var other = Traits("small", "fire");
        var none = RedactionTable.Parse("normalization: 2\nrows: []\n");
        var drop = RedactionTable.Parse($"normalization: 2\nrows:\n  - {{ book: mc, entry: elemental, field: name, span: {{ sha256: \"{SpanText.Sha256("Elemental")}\", length: 9 }}, action: drop-entry, reason: \"A test.\" }}\n");

        Assert.Contains("elemental", ImportPipeline.Run(book, spine, rows, none, "mc", otherPack: other).Final.Single(e => e.Type == "creature").Traits);
        var dropped = ImportPipeline.Run(book, spine, rows, drop, "mc", otherPack: other);
        Assert.DoesNotContain("elemental", dropped.Final.Single(e => e.Type == "creature").Traits);
        Assert.Equal(1, dropped.Creatures!.TraitsStripped);
    }

    [Fact]
    public void ABookReference_IsTakenOut_ButADcInParenthesesNeverIs()
    {
        Assert.Equal("It glows (DC 20) as told; (Escape DC 25) and (Glim Tome 2; DC 9).", EntriesStage.DropBookRefs("It glows (DC 20) as told (Glim Tome 12); (Escape DC 25) and (Glim Tome 2; DC 9)."));
        Assert.Equal("(see the glow)", EntriesStage.DropBookRefs("(see the glow; Glim Tome Two 4)"));
    }

    [Fact]
    public void TheBookReferencesARowLoses_MustBeTheNumberItPins()
    {
        var blocks = Book(StatLines());
        blocks[5] = Plain("rules", 590, 1, "A small spark of a creature that hums (Glim Tome 12).");
        var other = Traits("small", "elemental", "fire");

        var (pinned, _, _) = Run(blocks, "bookRefs: 1, ");
        Assert.Equal(1, ImportPipeline.ResolveCreatures(pinned, other)!.BookRefs);
        Assert.Equal("A small spark of a creature that hums.", Assert.Single(pinned.Single().Paragraphs));

        var (unpinned, _, _) = Run(blocks);
        Assert.Contains("bookRefs", Assert.Throws<DegreesException>(() => ImportPipeline.ResolveCreatures(unpinned, other)).Message);
    }

    [Fact]
    public void ABodyBlockAfterASubheadingInTheWideColumn_FailsAsOutsideAStatBlock()
    {
        var blocks = Book(StatLines());
        blocks.Insert(blocks.Count - 1, Plain("block-header", 300, 1, "ADJUSTING SPARKS"));
        blocks.Insert(blocks.Count - 1, Plain("body", 290, 1, "Loose lines under the sub-heading."));
        var ex = Assert.Throws<DegreesException>(() => Run(blocks));
        Assert.Contains("outside any stat block", ex.Message);
    }

    private const string LetterRow = "rows:\n  - {{ chapter: c, book: mc, parser: statblocks, target: creature, approved: false, {0}paths: [[\"Book\", \"A\"]] }}\n";

    private static List<SpineNode> Letters(int aEnd, int bookEnd, int? bStart = null)
    {
        var spine = new List<SpineNode> { new(0, "Book", new[] { "Book" }, 1, bookEnd, false), new(1, "A", new[] { "Book", "A" }, 1, aEnd, false) };
        if (bStart is { } b)
        {
            spine.Add(new(1, "B", new[] { "Book", "B" }, b, bookEnd, false));
        }

        return spine;
    }

    private static BlocksResult OnPages(params int[] pages) =>
        new(pages.Select((p, i) => new Block(p, 1, "body", Main, 0, 550, 700 - i, new List<string> { "x" })).ToList(), 0, 0, 0, new Dictionary<string, int>(), new List<int>(), new List<Block>(), new List<int>());

    [Fact]
    public void ALetterWithNoBookmarkAfterIt_EndsAfterItsOwnLastPage()
    {
        var book = OnPages(1, 1, 2, 3);
        var range = Assert.Single(TakeStage.Resolve(Letters(aEnd: 2, bookEnd: 3), book, TakeList.Parse(string.Format(LetterRow, string.Empty)).Rows));
        Assert.Equal(new[] { 1, 1, 2 }, range.BlocksIn(book).Select(b => b.Page));
    }

    [Fact]
    public void ALetterWithNoBlockOnItsPages_Fails()
    {
        var ex = Assert.Throws<DegreesException>(() => TakeStage.Resolve(Letters(aEnd: 1, bookEnd: 3), OnPages(3), TakeList.Parse(string.Format(LetterRow, string.Empty)).Rows));
        Assert.Contains("no block is on the bookmark's pages", ex.Message);
        Assert.Throws<DegreesException>(() => TakeStage.Resolve(Letters(aEnd: 1, bookEnd: 3), OnPages(), TakeList.Parse(string.Format(LetterRow, string.Empty)).Rows));
    }

    [Fact]
    public void ANextLetterOnTheSamePage_Fails()
    {
        var ex = Assert.Throws<DegreesException>(() => TakeStage.Resolve(Letters(aEnd: 1, bookEnd: 2, bStart: 1), OnPages(1, 2), TakeList.Parse(string.Format(LetterRow, string.Empty)).Rows));
        Assert.Contains("inside the range", ex.Message);
    }

    [Fact]
    public void PageGutters_PinOddAndEvenPages_AndAnythingButTwoPositiveValuesFails()
    {
        var spine = Letters(aEnd: 2, bookEnd: 2);
        var options = ImportPipeline.OptionsFor(spine, TakeList.Parse(string.Format(LetterRow, "pageGutters: [240, 371], ")).Rows);
        Assert.Equal((240d, 371d), (options.PinnedGutters[1], options.PinnedGutters[2]));
        Assert.Equal((0, 1), (TakeRow.PageSide(1), TakeRow.PageSide(2)));

        foreach (var bad in new[] { "[240]", "[240, 371, 400]", "[240, 0]" })
        {
            var ex = Assert.Throws<DegreesException>(() => ImportPipeline.OptionsFor(spine, TakeList.Parse(string.Format(LetterRow, $"pageGutters: {bad}, ")).Rows));
            Assert.Contains("pageGutters", ex.Message);
        }

        Assert.Throws<DegreesException>(() => ImportPipeline.OptionsFor(spine, TakeList.Parse(string.Format(LetterRow, "pageGutters: [240, 371], columns: 1, ")).Rows));
    }

    // The other pack also holds the universal ability the invented Strike's rider names (an approved creature's rider must resolve).
    private static Dictionary<string, List<OtherPackEntry>> Traits(params string[] keys)
    {
        var other = keys.ToDictionary(k => k, _ => new List<OtherPackEntry> { new("traits", "") });
        other["grab"] = new List<OtherPackEntry> { new("creature-abilities", "") };
        return other;
    }

    /// <summary>A lowercase Strike rider that is the creature's own ability resolves as a capitalized one does; one that names no ability stays text; a capitalized one that names no ability fails.</summary>
    [Theory]
    [InlineData("burst", 1, false)]
    [InlineData("lantern oil", 0, false)]
    [InlineData("Zap", 1, true)]
    public void AStrikeRider_ResolvesInEitherCase_OrStaysText_OrFails(string rider, int named, bool fails)
    {
        var lines = StatLines();
        lines[11] = L($"Melee [one-action] spark +12 (agile, reach 10 feet), Damage 1d8+3 fire plus {rider}", "Melee");
        var (parsed, _, _) = Run(Book(lines));
        var other = Traits("small", "elemental", "fire");

        if (fails)
        {
            Assert.Contains("rider", Assert.Throws<DegreesException>(() => ImportPipeline.ResolveCreatures(parsed, other)).Message);
            return;
        }

        Assert.Equal(named, ImportPipeline.ResolveCreatures(parsed, other)!.RidersNamed);
    }

    /// <summary>A trait a drop row removed leaves the creature's trait line; a trait that ships nowhere and no row removed fails an approved creature.</summary>
    [Fact]
    public void ATraitADropRowRemoved_IsTakenOff_AndAnyOtherUnresolvedTraitFails()
    {
        (ParsedEntry, FinalEntry) Pair() => (new ParsedEntry { Id = "ember-wisp", Type = "creature", Name = "Ember Wisp", Creature = new CreatureParts() },
            new FinalEntry { Id = "ember-wisp", Type = "creature", Name = "Ember Wisp", Approved = true, Traits = new List<string> { "fire", "zorvane" } });
        var other = Traits("fire");

        var kept = Pair();
        Assert.Equal(1, ImportPipeline.CheckCreatureLinks(new[] { kept }, other, new HashSet<string>(StringComparer.Ordinal) { "zorvane" }).TraitsStripped);
        Assert.Equal(new[] { "fire" }, kept.Item2.Traits);

        Assert.Contains("zorvane", Assert.Throws<DegreesException>(() => ImportPipeline.CheckCreatureLinks(new[] { Pair() }, other)).Message);
    }

    [Fact]
    public void ATraitNoPackHolds_FailsTheResolution()
    {
        var (parsed, _, _) = Run(Book(StatLines()));
        var other = new Dictionary<string, List<OtherPackEntry>> { ["small"] = new() { new("traits", "") }, ["grab"] = new() { new("creature-abilities", "") } };
        var ex = Assert.Throws<DegreesException>(() => ImportPipeline.ResolveCreatures(parsed, other));
        Assert.Contains("trait", ex.Message);
    }
}
