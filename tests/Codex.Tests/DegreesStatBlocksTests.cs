using Codex.ContentImport.Degrees;
using Codex.ContentImport.Pdf;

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
    [InlineData("Grab or burst", 2, false)]
    [InlineData("Grab or Zap", 1, true)]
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

    /// <summary>
    /// Misprints the reader takes as meant (each counted): a comma before a defense label, a semicolon before the other speeds, "and" for "plus" before a rider, a Melee label on a Strike with a
    /// range trait, a Strike name before its action icon, a class's focus spell heading, and an affliction's lead sentence that runs into its first label.
    /// </summary>
    [Theory]
    [InlineData(8, "HP 40, Immunities fire; Weaknesses cold 5", "HP", "immunities", "{ type: \"fire\" }")]
    [InlineData(10, "Speed 20 feet; fly 40 feet", "Speed", "speeds", "{ type: fly, value: 40 }")]
    [InlineData(10, "Speed 20 feet; fly 40 feet, glide", "Speed", "speeds", "{ type: fly, value: 40, note: \"glide\" }")]
    [InlineData(11, "Melee [one-action] spark +12 (agile), Damage 1d8+3 fire and burst", "Melee", "strikes", "riders: [\"burst\"]")]
    [InlineData(11, "Melee [one-action] spark +12 (agile, range 30 feet), Damage 1d8+3 fire", "Melee", "strikes", "range: ranged")]
    [InlineData(11, "Melee spark [one-action] +12 (agile), Damage 1d8+3 fire", "Melee", "strikes", "{ name: \"spark\"")]
    public void AMisprintTheReaderKnows_IsReadAsMeant(int line, string text, string label, string key, string expected)
    {
        var lines = StatLines();
        lines[line] = L(text, label);

        var (parsed, _, _) = Run(Book(lines));

        Assert.Contains(expected, Raw(Assert.Single(parsed), key));
    }

    [Fact]
    public void AClassFocusSpellHeading_IsReadAsFocusSpells_OfTheClassTradition()
    {
        var lines = StatLines();
        lines[12] = L("Cleric Domain Spells 1 Focus Point, DC 20; 2nd glow touch", "Cleric Domain Spells");
        lines[13] = L("Druid Order Spells (2 Focus Points), DC 20; 2nd leaf touch", "Druid Order Spells");

        var (parsed, _, _) = Run(Book(lines));

        var wisp = Assert.Single(parsed);
        Assert.DoesNotContain(wisp.Features, f => f.Name.Contains("Spells", StringComparison.Ordinal));
        ImportPipeline.ResolveCreatures(parsed, Traits("small", "elemental", "fire"));
        var spells = Raw(wisp, "spellcasting");
        Assert.Contains("tradition: divine", spells);
        Assert.Contains("tradition: primal", spells);
        Assert.Contains("kind: focus", spells);
    }

    [Fact]
    public void AnAfflictionLeadSentence_EndsWithAPeriod()
    {
        var lines = StatLines();
        lines[14] = L("Glow Rot (disease) Stones are immune; Saving Throw DC 18 Fortitude; Stage 1 dazzled (1 day); Stage 2 blinded (1 day)", "Glow Rot",
            new List<string> { "Saving Throw", "Stage 1", "Stage 2" });

        var (parsed, _, _) = Run(Book(lines));

        var rot = Assert.Single(Assert.Single(parsed).Features, f => f.Name == "Glow Rot");
        Assert.Contains(rot.Parts, p => p.Label.Length == 0 && p.Text == "Stones are immune.");
    }

    /// <summary>A Strike named for a coined weapon is said by the row's featureNames key for its name, in lowercase.</summary>
    [Fact]
    public void AStrikeName_TheRowRenames_IsSaidByTheRowsName()
    {
        var (parsed, _, _) = Run(Book(StatLines()), $"featureNames: {{ \"{Denylist.Hash("spark")}\": Ember Lash }}, ");

        Assert.Contains("{ name: \"ember lash\"", Raw(Assert.Single(parsed), "strikes"));
    }

    /// <summary>A missing comma between two skills is put back, but never inside a skill's parenthesized note.</summary>
    [Theory]
    [InlineData("Acrobatics +10 Stealth +8", "Acrobatics +10, Stealth +8")]
    [InlineData("Athletics +7 (+9 Climb +2), Stealth +8", "Athletics +7 (+9 Climb +2), Stealth +8")]
    public void AMissingSkillComma_IsPutBack_OutsideParentheses(string value, string expected)
    {
        Assert.Equal(expected, EntriesStage.SkillCommas(value));
    }

    /// <summary>A row that pins stat blocks with a trait no glossary defines, and drops none, fails as a wrong count does.</summary>
    [Fact]
    public void ARowPinningUnknownTraits_ThatDropsNone_Fails()
    {
        ImportPipeline.LastUnknownTraits = new List<ParsedEntry>();

        Assert.Equal(0, ImportPipeline.CheckUnknownTraits(Array.Empty<string>(), new[] { new TakeRow() }));
        Assert.Contains("unknownTraitsDropped", Assert.Throws<DegreesException>(() => ImportPipeline.CheckUnknownTraits(Array.Empty<string>(), new[] { new TakeRow { UnknownTraitsDropped = 1 } })).Message);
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
        // The resolution only records the stat block; the run fails once the redaction rows have run and it still ships (CheckUnknownTraits).
        ImportPipeline.ResolveCreatures(parsed, other);
        var ex = Assert.Throws<DegreesException>(() => ImportPipeline.CheckUnknownTraits(parsed.Select(e => e.Id).ToList()));
        Assert.Contains("neither a trait", ex.Message);
    }

    /// <summary>
    /// A stat block with a trait no pack holds may only leave the run through a drop-entry row of its own take-list row, and that row must pin how many it drops (unknownTraitsDropped):
    /// dropped and pinned it is counted; shipped, or dropped with a pin that differs, it fails the run.
    /// </summary>
    [Theory]
    [InlineData(false, 1, null)]
    [InlineData(true, 1, "neither a trait")]
    [InlineData(false, 0, "unknownTraitsDropped")]
    [InlineData(false, 2, "unknownTraitsDropped")]
    public void AStatBlockWithAnUnknownTrait_IsCountedOnlyWhenARowDropsIt_AndTheRowPinsIt(bool shipped, int pin, string? fails)
    {
        var (parsed, _, _) = Run(Book(StatLines()));
        foreach (var e in parsed.Where(e => e.Creature != null))
        {
            e.Creature!.RowUnknownTraitsDropped = pin;
        }

        var other = new Dictionary<string, List<OtherPackEntry>> { ["small"] = new() { new("traits", "") }, ["grab"] = new() { new("creature-abilities", "") } };
        ImportPipeline.ResolveCreatures(parsed, other);
        var kept = parsed.Select(e => e.Id).Where(id => shipped || !ImportPipeline.LastUnknownTraits!.Any(c => c.Id == id)).ToList();

        if (fails != null)
        {
            Assert.Contains(fails, Assert.Throws<DegreesException>(() => ImportPipeline.CheckUnknownTraits(kept)).Message);
            return;
        }

        Assert.Equal(1, ImportPipeline.CheckUnknownTraits(kept));
    }

    /// <summary>
    /// A trait no pack holds that a template section of the creature's own row grants ("the ... trait") is taken off and counted; granted by a template of another row, or named by a template without
    /// granting it, it still fails the run.
    /// </summary>
    [Theory]
    [InlineData(0, "Glimmerkin", "A glimmerkin gains the elemental trait.", false)]
    [InlineData(0, "glimmerkin", "A glimmerkin gains the glowing, elemental, and bright traits.", false)]
    [InlineData(1, "Glimmerkin", "A glimmerkin gains the elemental trait.", true)]
    [InlineData(0, "Glimmerkin", "An elemental creature glows. It gains the bright trait.", true)]
    [InlineData(0, "Emberkin", "An emberkin gains the elemental trait.", true)]
    [InlineData(0, "Glimmerkin", "A glimmerkin loses the elemental trait and gains the bright trait.", true)]
    public void ATraitOnlyASameRowTemplateGrants_IsTakenOff_AndAnyOtherStillFails(int rowOffset, string family, string templateText, bool fails)
    {
        // A case that takes the key off pins one stripped key; a case that fails pins none, so a strip it should not have made fails on templateTraits before the unknown trait is checked.
        var (parsed, _, _) = Run(Book(StatLines()), fails ? string.Empty : "templateTraits: 1, ");
        parsed.Add(new ParsedEntry { Id = "making-glimmerkin", Type = "rule", Folder = "rules", Name = "Making Glimmerkin", Template = true, TemplateFamily = family, RowNumber = parsed[0].RowNumber + rowOffset, Paragraphs = new() { templateText }, Parts = new() { new LabelledText(string.Empty, templateText) } });
        var other = new Dictionary<string, List<OtherPackEntry>>
        {
            ["small"] = new() { new("traits", "") },
            ["fire"] = new() { new("traits", "") },
            ["grab"] = new() { new("creature-abilities", "") },
        };

        if (fails)
        {
            // Not taken off, so the stat block is recorded as one with an unknown trait and fails the run once it still ships after the rows.
            ImportPipeline.ResolveCreatures(parsed, other);
            var message = Assert.Throws<DegreesException>(() => ImportPipeline.CheckUnknownTraits(parsed.Select(e => e.Id).ToList())).Message;
            Assert.Contains("neither a trait", message);
            return;
        }

        var counts = ImportPipeline.ResolveCreatures(parsed, other)!;
        Assert.Equal(1, counts.TemplateTraitsStripped);
        Assert.Equal(new[] { "small", "fire" }, parsed[0].Traits);
    }

    /// <summary>The trait keys a row's templates take off its creatures must be the number the row pins (templateTraits).</summary>
    [Fact]
    public void TheTraitKeysATemplateTakesOff_MustBeTheNumberTheRowPins()
    {
        var (parsed, _, _) = Run(Book(StatLines()));
        parsed.Add(new ParsedEntry { Id = "making-glimmerkin", Type = "rule", Folder = "rules", Name = "Making Glimmerkin", Template = true, TemplateFamily = "Glimmerkin", RowNumber = parsed[0].RowNumber, Paragraphs = new() { "A glimmerkin gains the elemental trait." }, Parts = new() { new LabelledText(string.Empty, "A glimmerkin gains the elemental trait.") } });

        Assert.Contains("templateTraits", Assert.Throws<DegreesException>(() => ImportPipeline.ResolveCreatures(parsed, Traits("small", "fire"))).Message);
    }

    /// <summary>Only the list right after "gains the" is granted: no other word of the sentence.</summary>
    [Theory]
    [InlineData("It gains the fire and earth traits.", "earth,fire")]
    [InlineData("It gains the fire, earth, and water traits.", "earth,fire,water")]
    [InlineData("It loses the fire trait.", "")]
    [InlineData("The elemental trait is gone; it gains the bright trait.", "bright")]
    public void GrantedTraits_AreOnlyTheListAfterGainsThe(string text, string expected) =>
        Assert.Equal(expected, string.Join(",", ImportPipeline.GrantedTraits(text).OrderBy(t => t, StringComparer.Ordinal)));

    /// <summary>
    /// A creature's spell note is a field a redaction row reaches (<c>spell-note:</c> and the spell's slug): a replace row's text is the note the spellcasting rows say, and a cut row leaves the
    /// spell with no note. With no row, the note is as printed.
    /// </summary>
    [Fact]
    public void ARedactionRow_ReachesACreaturesSpellNote()
    {
        var lines = StatLines().ToList();
        lines[12] = L("Arcane Innate Spells DC 20, attack +12; 2nd zap bolt (to the Glow Realm only); Cantrips", "Arcane Innate Spells");
        var spine = new List<SpineNode> { new(0, "Book", new[] { "Book" }, 1, 1, false), new(1, "A", new[] { "Book", "A" }, 1, 1, false) };
        var book = new BlocksResult(Book(lines.ToArray()), 0, 0, 0, new Dictionary<string, int>(), new List<int>(), new List<Block>(), new List<int>());
        var rows = TakeList.Parse("rows:\n  - { chapter: c, book: mc, parser: statblocks, target: creature, approved: true, paths: [[\"Book\", \"A\"]] }\n").Rows;
        var other = Traits("small", "elemental", "fire");
        var span = $"span: {{ sha256: \"{SpanText.Sha256("to the Glow Realm only")}\", length: 22 }}";
        string Spells(RedactionTable table) =>
            ImportPipeline.Run(book, spine, rows, table, "mc", otherPack: other).Final.Single(e => e.Type == "creature").Raw.Single(r => r.Label == "spellcasting").Text;

        Assert.Contains("note: \"to the Glow Realm only\"", Spells(RedactionTable.Parse("normalization: 2\nrows: []\n")));
        var replaced = Spells(RedactionTable.Parse($"normalization: 2\nrows:\n  - {{ book: mc, entry: fizzle-wisp, field: \"spell-note:zap-bolt\", {span}, action: replace, text: \"to a realm of light only\", reason: \"A test.\" }}\n"));
        Assert.Contains("note: \"to a realm of light only\"", replaced);
        Assert.DoesNotContain("Glow Realm", replaced);
        var cut = Spells(RedactionTable.Parse($"normalization: 2\nrows:\n  - {{ book: mc, entry: fizzle-wisp, field: \"spell-note:zap-bolt\", {span}, action: cut, reason: \"A test.\" }}\n"));
        Assert.DoesNotContain("note:", cut);
    }

    /// <summary>
    /// Misprints of the E to N pages read as meant: a missing comma between modifiers, a comma for the semicolon before the senses and after the Will save, a space inside a Strike's bonus,
    /// a comma before a rank or a cantrip group, an empty spell item, a spell group with no rank (it goes on the group before it), and a creature of two parts with an HP line each.
    /// </summary>
    [Fact]
    public void TheEToNMisprints_AreReadAsMeant()
    {
        EntriesStage.TakeRepairs();
        var lines = StatLines("Str +1, Dex +4, Con +2 Int –1, Wis +0, Cha +3").ToList();
        lines[0] = L("Perception +9, darkvision", "Perception");
        lines[7] = L("AC 19; Fort +8, Ref +11, Will +7, +2 status to all saves vs. magic", "AC");
        lines[8] = L("HP (body) 40, glow regrowth", "HP");
        lines.Insert(9, L("HP (tail) 10, tail regrowth; Immunities fire", "HP"));
        lines[12] = L("Melee [one-action] spark + 12 (agile), Damage 1d8+3 fire", "Melee");
        lines[13] = L("Arcane Innate Spells DC 20, attack +12; 2nd zap bolt (×2), glow, ; dim (at will), 1st", "Arcane Innate Spells");
        lines[14] = L("flicker, Cantrips (2nd) twinkle");

        var wisp = Assert.Single(Run(Book(lines.ToArray())).Parsed);

        Assert.Equal(new[] { "1", "4", "2", "-1", "0", "3" }, new[] { "str", "dex", "con", "int", "wis", "cha" }.Select(k => Raw(wisp, k)));
        Assert.Equal("darkvision", Assert.Single(wisp.Extracted, x => x.Label == "senses").Text);
        Assert.Equal("7", Raw(wisp, "saveWis"));
        Assert.Equal("40", Raw(wisp, "hitPoints"));
        Assert.Contains("{ type: \"fire\" }", Raw(wisp, "immunities"));
        var note = Assert.Single(wisp.Extracted, x => x.Label == "saveNote").Text;
        Assert.Contains("+2 status to all saves vs. magic", note);
        Assert.Contains("HP (body); glow regrowth; HP (tail) 10, tail regrowth", note);
        Assert.Contains("bonus: 12,", Raw(wisp, "strikes"));
        var casting = Assert.Single(wisp.Creature!.Spellcasting);
        Assert.Equal(new[] { (2, false, "zap bolt, glow, dim"), (1, false, "flicker"), (2, true, "twinkle") },
            casting.Ranks.Select(r => (r.Rank, r.Cantrips, string.Join(", ", r.Spells.Select(s => s.Name)))).ToArray());
        Assert.Equal(1, EntriesStage.TakeRepairs().GetValueOrDefault("spell group with no rank read as the group before it"));
    }

    /// <summary>A word of capitals set apart at the end of a stat line (a picture's label on the same baseline) is no part of the line; it is taken off and counted.</summary>
    [Fact]
    public void APictureLabelWordAtAStatLinesEnd_IsTakenOff()
    {
        EntriesStage.TakeRepairs();
        var lines = StatLines().ToList();
        lines[14] = ("Burst [two-actions] (fire) The wisp bursts. GLOWING", new LineInfo(Main, 550, "Burst", new List<LineCell> { new(Main, "Burst [two-actions] (fire) The wisp bursts.", 450), new(500, "GLOWING", 550) }));

        var wisp = Assert.Single(Run(Book(lines.ToArray())).Parsed);

        Assert.Equal("The wisp bursts.", wisp.Features[2].Render());
        Assert.Equal(1, EntriesStage.TakeRepairs().GetValueOrDefault("picture label word taken off a stat line's end"));
    }

    /// <summary>
    /// A heading with no title line under it whose text holds an ability list (a template: how to make a creature of the kind) is one rule entry of the row's category (Q6): its rules text, its
    /// sub-headings and its abilities, with book references taken out. A heading with no ability list and no title line stays read past.
    /// </summary>
    [Fact]
    public void ATemplateSection_IsOneRuleEntry_AndAHeadingWithNoAbilityListStaysReadPast()
    {
        var blocks = Book(StatLines());
        blocks.InsertRange(4, new[]
        {
            Plain("entry-header", 660, 1, "Making Glimmerkin"),
            Plain("rules", 655, 1, "Raise the creature's level by 1."),
            Plain("block-header", 650, 1, "Glimmerkin Abilities"),
            Plain("rules", 645, 1, "A glimmerkin gains the following ability."),
            B("body", 640, 1, L("Glow The creature glows (page 12).", "Glow")),
            Plain("entry-header", 630, 1, "Glimmerkin Lore"),
            Plain("rules", 625, 1, "Glimmerkin are old."),
        });

        var (parsed, all, ranges) = Run(blocks, "category: Creatures, ");

        Assert.Single(parsed, e => e.Type == "creature");
        var rule = Assert.Single(parsed, e => e.Type == "rule");
        Assert.Equal(("Making Glimmerkin", "making-glimmerkin", "Creatures", "rules"), (rule.Name, rule.Id, rule.Category, rule.Folder));
        Assert.Equal("Raise the creature's level by 1.\nGlimmerkin Abilities\nA glimmerkin gains the following ability.\n**Glow.** The creature glows.", rule.Render());

        var scan = EntriesStage.ScanStatBlocks(ranges[0].BlocksIn(new BlocksResult(all, 0, 0, 0, new Dictionary<string, int>(), new List<int>())));
        Assert.Single(scan.Templates!);
        Assert.Equal(1, scan.Orphans);
        Assert.DoesNotContain(scan.ReadPast, b => b.Lines[0].StartsWith("Raise", StringComparison.Ordinal));
    }

    /// <summary>A heading whose first body block comes before any sub-heading of an ability list (an item's curse, a religion's benefits) is no template: it is read past and counted (Q6).</summary>
    [Fact]
    public void AHeadingWithABodyButNoAbilityListHeading_IsReadPastAndCounted()
    {
        var blocks = Book(StatLines());
        blocks.InsertRange(4, new[]
        {
            Plain("entry-header", 660, 1, "Glimmer Lantern"),
            Plain("rules", 655, 1, "Wearing the lantern is risky."),
            B("body", 650, 1, L("Glimmer Curse (curse) The wearer glows.", "Glimmer Curse")),
            Plain("block-header", 640, 1, "Lantern Lore"),
            B("body", 635, 1, L("Glow The lantern glows.", "Glow")),
        });

        var (parsed, all, ranges) = Run(blocks, "category: Creatures, ");

        Assert.DoesNotContain(parsed, e => e.Type == "rule");
        Assert.Single(parsed, e => e.Type == "creature");
        var scan = EntriesStage.ScanStatBlocks(ranges[0].BlocksIn(new BlocksResult(all, 0, 0, 0, new Dictionary<string, int>(), new List<int>())));
        Assert.Equal(1, scan.ListlessSections);
        Assert.Empty(scan.Templates!);
        Assert.Contains(scan.ReadPast, b => b.Lines[0].StartsWith("Glimmer Curse", StringComparison.Ordinal));
    }

    /// <summary>The headings with text but no ability list a row's ranges read past must be the number the row pins (listlessSections).</summary>
    [Fact]
    public void TheListlessSectionsARowReadsPast_MustBeTheNumberItPins()
    {
        var blocks = Book(StatLines());
        blocks.InsertRange(4, new[]
        {
            Plain("entry-header", 660, 1, "Glimmer Lantern"),
            Plain("rules", 655, 1, "Wearing the lantern is risky."),
            B("body", 650, 1, L("Glimmer Curse (curse) The wearer glows.", "Glimmer Curse")),
        });
        var other = Traits("small", "elemental", "fire");

        var (pinned, _, _) = Run(blocks, "category: Creatures, listlessSections: 1, ");
        Assert.NotNull(ImportPipeline.ResolveCreatures(pinned, other));

        var (unpinned, _, _) = Run(blocks, "category: Creatures, ");
        Assert.Contains("listlessSections", Assert.Throws<DegreesException>(() => ImportPipeline.ResolveCreatures(unpinned, other)).Message);
    }

    /// <summary>
    /// A heading the row lists by hash (templateHeadings) is a template even when an ability opens its text before the sub-heading of its list: a rule entry, not a section read past. Every listed
    /// hash must name such a heading of the row's ranges, or the run fails.
    /// </summary>
    [Fact]
    public void AHeadingTheRowListsByHash_IsATemplate_AndEveryListedHashMustNameOne()
    {
        var blocks = Book(StatLines());
        blocks.InsertRange(4, new[]
        {
            Plain("entry-header", 660, 1, "Glimmer Lantern"),
            Plain("rules", 655, 1, "Wearing the lantern is risky."),
            B("body", 650, 1, L("Glimmer Curse (curse) The wearer glows.", "Glimmer Curse")),
            Plain("block-header", 640, 1, "Lantern Lore"),
            B("body", 635, 1, L("Glow The lantern glows.", "Glow")),
        });
        var other = Traits("small", "elemental", "fire");

        var (parsed, all, ranges) = Run(blocks, $"category: Creatures, templateHeadings: [{Denylist.Hash("glimmer lantern")}], ");

        Assert.Single(parsed, e => e.Type == "rule");
        Assert.Single(parsed, e => e.Type == "creature");
        var scan = EntriesStage.ScanStatBlocks(ranges[0].BlocksIn(new BlocksResult(all, 0, 0, 0, new Dictionary<string, int>(), new List<int>())), new[] { Denylist.Hash("glimmer lantern") });
        Assert.Equal(0, scan.ListlessSections);
        Assert.Equal(1, scan.TemplateHeadingsUsed);
        Assert.NotNull(ImportPipeline.ResolveCreatures(parsed, other));

        var (stray, _, _) = Run(blocks, $"category: Creatures, listlessSections: 1, templateHeadings: [{Denylist.Hash("lantern of nothing")}], ");
        Assert.Contains("templateHeadings", Assert.Throws<DegreesException>(() => ImportPipeline.ResolveCreatures(stray, other)).Message);

        // Two headings under one listed hash, with another listed hash naming none: the count matches, but a hash must name exactly one heading. (Two such headings of one range
        // share an id and fail before; the pin holds across a row's ranges all the same.)
        var (doubled, _, _) = Run(blocks, $"category: Creatures, templateHeadings: [{Denylist.Hash("glimmer lantern")}, {Denylist.Hash("lantern of nothing")}], ");
        var first = Assert.Single(doubled, e => e.Type == "creature").Creature!;
        first.TemplateHeadingsUsed = 2;
        first.TemplateHashesUsed = new List<string> { Denylist.Hash("glimmer lantern"), Denylist.Hash("glimmer lantern") };
        Assert.Contains("templateHeadings", Assert.Throws<DegreesException>(() => ImportPipeline.ResolveCreatures(doubled, other)).Message);
    }

    /// <summary>
    /// Skill-line misprints of the O to Z stat blocks: a skill printed by its verb ("Intimidate") is read as the skill, and a missing comma between two skills parts them all the same (counted).
    /// Any other unknown skill name still fails.
    /// </summary>
    [Fact]
    public void AShortSkillName_AndAMissingCommaBetweenSkills_AreRead()
    {
        EntriesStage.TakeRepairs();
        var lines = StatLines().ToList();
        lines[2] = L("Skills Acrobatics +10 Intimidate +8, Craft +4, Ember Lore +6", "Skills");

        var skills = Raw(Assert.Single(Run(Book(lines.ToArray())).Parsed), "printedSkills");

        Assert.Contains("{ skill: \"acrobatics\", bonus: 10 }", skills);
        Assert.Contains("{ skill: \"intimidation\", bonus: 8 }", skills);
        Assert.Contains("{ skill: \"crafting\", bonus: 4 }", skills);
        Assert.Contains("{ skill: \"lore:ember\", bonus: 6 }", skills);
        Assert.Equal(1, EntriesStage.TakeRepairs().GetValueOrDefault("missing comma between two skills"));

        lines[2] = L("Skills Acrobatics +10, Sneaky +8", "Skills");
        Assert.Throws<DegreesException>(() => Run(Book(lines.ToArray())));
    }

    /// <summary>
    /// Spell-line misprints of the O to Z stat blocks: a rank group right after the DC part with no semicolon starts a group, and a missing comma after a spell's note before a lowercase spell
    /// name parts the two spells; both are counted.
    /// </summary>
    [Fact]
    public void AMissingSemicolonAfterTheDc_AndAMissingCommaAfterASpellsNote_AreRead()
    {
        EntriesStage.TakeRepairs();
        var lines = StatLines().ToList();
        lines[12] = L("Arcane Innate Spells DC 20, attack +12 2nd zap bolt (×2) glow; Cantrips", "Arcane Innate Spells");

        var casting = Assert.Single(Assert.Single(Run(Book(lines.ToArray())).Parsed).Creature!.Spellcasting);

        Assert.Equal(20, casting.Dc);
        Assert.Equal(2, casting.Ranks[0].Rank);
        Assert.Equal(new[] { "zap bolt", "glow" }, casting.Ranks[0].Spells.Select(s => s.Name));
        var repairs = EntriesStage.TakeRepairs();
        Assert.Equal(1, repairs.GetValueOrDefault("missing semicolon after a spellcasting DC"));
        Assert.Equal(1, repairs.GetValueOrDefault("missing comma between two spells"));
    }

    /// <summary>A first spell group printed with no rank, in the plain shape, is a group of its own with no rank (rank 0), counted in the row's spellGroupsJoined pin.</summary>
    [Fact]
    public void AFirstSpellGroupWithNoRank_IsAGroupWithNoRank_AndTheRowPinsIt()
    {
        var lines = StatLines().ToList();
        lines[12] = L("Arcane Innate Spells DC 20, attack +12; glow, dim (at will); 2nd zap bolt (×2); Cantrips", "Arcane Innate Spells");
        var other = Traits("small", "elemental", "fire");

        var (pinned, _, _) = Run(Book(lines.ToArray()), "spellGroupsJoined: 1, ");
        var first = pinned.Single().Creature!.Spellcasting.Single().Ranks[0];
        Assert.Equal(0, first.Rank);
        Assert.Equal(new[] { "glow", "dim" }, first.Spells.Select(s => s.Name));
        Assert.NotNull(ImportPipeline.ResolveCreatures(pinned, other));

        var (unpinned, _, _) = Run(Book(lines.ToArray()));
        Assert.Contains("spellGroupsJoined", Assert.Throws<DegreesException>(() => ImportPipeline.ResolveCreatures(unpinned, other)).Message);
    }

    /// <summary>A spell group with no rank joins the group before it only in the plain shape (lowercase names, optional notes); the row pins how many; any other shape fails.</summary>
    [Fact]
    public void ASpellGroupWithNoRank_JoinsOnlyInThePlainShape_AndTheRowPinsHowMany()
    {
        var lines = StatLines().ToList();
        lines[12] = L("Arcane Innate Spells DC 20, attack +12; 2nd zap bolt (×2); glow, dim (at will); Cantrips", "Arcane Innate Spells");
        var other = Traits("small", "elemental", "fire");

        var (pinned, _, _) = Run(Book(lines.ToArray()), "spellGroupsJoined: 1, ");
        Assert.Equal("zap bolt, glow, dim", string.Join(", ", pinned.Single().Creature!.Spellcasting.Single().Ranks[0].Spells.Select(s => s.Name)));
        Assert.NotNull(ImportPipeline.ResolveCreatures(pinned, other));

        var (unpinned, _, _) = Run(Book(lines.ToArray()));
        Assert.Contains("spellGroupsJoined", Assert.Throws<DegreesException>(() => ImportPipeline.ResolveCreatures(unpinned, other)).Message);

        lines[12] = L("Arcane Innate Spells DC 20, attack +12; 2nd zap bolt (×2); Glow Bolt; Cantrips", "Arcane Innate Spells");
        Assert.Contains("spell group", Assert.Throws<DegreesException>(() => Run(Book(lines.ToArray()))).Message);
    }

    /// <summary>A comma before a rank group is the semicolon only outside parentheses: a note that lists a rank stays whole.</summary>
    [Theory]
    [InlineData("2nd zap bolt, 1st glow", "2nd zap bolt; 1st glow")]
    [InlineData("2nd zap bolt (glow, 3rd only), 1st dim", "2nd zap bolt (glow, 3rd only); 1st dim")]
    [InlineData("2nd zap bolt, Cantrips (1st) twinkle", "2nd zap bolt; Cantrips (1st) twinkle")]
    [InlineData("2nd zap bolt, (1st) twinkle", "2nd zap bolt; (1st) twinkle")]
    public void ACommaBeforeARankGroup_IsTheSemicolonOnlyOutsideParentheses(string value, string expected) =>
        Assert.Equal(expected, EntriesStage.CommaBeforeGroupAsSemicolon(value));

    /// <summary>A row that changes one spell's note leaves another spell with the same note as printed.</summary>
    [Fact]
    public void ARowOnOneSpellsNote_LeavesAnotherSpellWithTheSameNote()
    {
        var lines = StatLines().ToList();
        lines[12] = L("Arcane Innate Spells DC 20, attack +12; 2nd zap bolt (at will), glow (at will); Cantrips", "Arcane Innate Spells");
        var book = new BlocksResult(Book(lines.ToArray()), 0, 0, 0, new Dictionary<string, int>(), new List<int>(), new List<Block>(), new List<int>());
        var rows = TakeList.Parse("rows:\n  - { chapter: c, book: mc, parser: statblocks, target: creature, approved: true, paths: [[\"Book\", \"A\"]] }\n").Rows;
        var other = Traits("small", "elemental", "fire");
        other["zap-bolt"] = new() { new("spells", "") };
        other["glow"] = new() { new("spells", "") };
        var table = RedactionTable.Parse($"normalization: 2\nrows:\n  - {{ book: mc, entry: fizzle-wisp, field: \"spell-note:zap-bolt\", span: {{ sha256: \"{SpanText.Sha256("at will")}\", length: 7 }}, action: replace, text: \"once a day\", reason: \"A test.\" }}\n");

        var spells = ImportPipeline.Run(book, Spine, rows, table, "mc", otherPack: other).Final.Single(e => e.Type == "creature").Raw.Single(r => r.Label == "spellcasting").Text;

        Assert.Contains("{ spell: zap-bolt, note: \"once a day\" }", spells);
        Assert.Contains("{ spell: glow, note: \"at will\" }", spells);
    }

    /// <summary>
    /// A Lore skill's subject is a field a redaction row reaches by the skill's place (<c>lore-skill:0</c>): a replace row re-keys the skill, a cut row takes the skill out, and the row's key
    /// never says the subject.
    /// </summary>
    [Fact]
    public void ARedactionRow_ReachesALoreSkillsSubject()
    {
        var book = new BlocksResult(Book(StatLines()), 0, 0, 0, new Dictionary<string, int>(), new List<int>(), new List<Block>(), new List<int>());
        var rows = TakeList.Parse("rows:\n  - { chapter: c, book: mc, parser: statblocks, target: creature, approved: true, paths: [[\"Book\", \"A\"]] }\n").Rows;
        var other = Traits("small", "elemental", "fire");
        var span = $"span: {{ sha256: \"{SpanText.Sha256("Ember")}\", length: 5 }}";
        string Skills(string action) =>
            ImportPipeline.Run(book, Spine, rows, RedactionTable.Parse($"normalization: 2\nrows:\n  - {{ book: mc, entry: fizzle-wisp, field: \"lore-skill:0\", {span}, {action}, reason: \"A test.\" }}\n"), "mc", otherPack: other)
                .Final.Single(e => e.Type == "creature").Raw.Single(r => r.Label == "printedSkills").Text;

        var replaced = Skills("action: replace, text: \"Fire\"");
        Assert.Contains("{ skill: \"lore:fire\", bonus: 6 }", replaced);
        Assert.DoesNotContain("lore:ember", replaced);
        var cut = Skills("action: cut");
        Assert.DoesNotContain("lore:", cut);
        Assert.Contains("{ skill: \"acrobatics\", bonus: 10 }", cut);
    }

    /// <summary>An ability a featureNames rename gave a universal ability's name links it only when the row lists that ability (renamedLinks); otherwise the run fails.</summary>
    [Fact]
    public void ARenameThatLandsOnAUniversalAbility_LinksOnlyWhenTheRowListsIt()
    {
        List<ParsedEntry> Renamed(string extra)
        {
            var (parsed, _, _) = Run(Book(StatLines()), extra);
            parsed[0].Features[2].BookName = parsed[0].Features[2].Name;
            parsed[0].Features[2].Name = "Grab";
            return parsed;
        }

        var listed = Renamed("renamedLinks: [grab], ");
        ImportPipeline.ResolveCreatures(listed, Traits("small", "elemental", "fire"));
        Assert.Equal("grab", listed[0].Features[2].Ability);

        Assert.Contains("renamedLinks", Assert.Throws<DegreesException>(() => ImportPipeline.ResolveCreatures(Renamed(string.Empty), Traits("small", "elemental", "fire"))).Message);
    }

    /// <summary>A resistance with a number and no type, whose exception names only physical materials, is physical (a misprint); any other such item fails.</summary>
    [Theory]
    [InlineData("HP 40; Resistances 5 (except silver); Weaknesses cold 5", false)]
    [InlineData("HP 40; Resistances 5 (except fire); Weaknesses cold 5", true)]
    [InlineData("HP 40; Weaknesses 5", true)]
    public void AResistanceWithANumberAndNoType_IsPhysicalOnlyWithAMaterialException(string hp, bool fails)
    {
        var lines = StatLines().ToList();
        lines[8] = L(hp, "HP");
        if (fails)
        {
            Assert.Contains("no type", Assert.Throws<DegreesException>(() => Run(Book(lines.ToArray()))).Message);
            return;
        }

        Assert.Contains("{ type: \"physical\", value: 5, exception: \"except silver\" }", Raw(Assert.Single(Run(Book(lines.ToArray())).Parsed), "resistances"));
    }

    /// <summary>A bold number inside an ability's text is an item of a numbered list: it stays in the ability's text, never a new ability.</summary>
    [Fact]
    public void ANumberedListItem_StaysInItsAbilitysText()
    {
        EntriesStage.TakeRepairs();
        var lines = StatLines().ToList();
        lines[14] = L("Burst [two-actions] (fire) The wisp bursts and rolls 1d2", "Burst");
        lines.Add(L("1 sparks fly. 2 smoke rises.", "1"));

        var wisp = Assert.Single(Run(Book(lines.ToArray())).Parsed);

        Assert.Equal(new[] { "Warm Glow", "Flicker", "Burst" }, wisp.Features.Select(f => f.Name));
        Assert.Contains("1d2; 1 sparks fly.", wisp.Features[2].Render());
        Assert.Equal(1, EntriesStage.TakeRepairs().GetValueOrDefault("numbered list item kept in its ability's text"));
    }

    /// <summary>A spellcasting heading may give the kind before the tradition ("Innate Arcane Spells"); a ritual group may give its rank first ("2nd a, b").</summary>
    [Fact]
    public void ASpellHeadingInEitherOrder_AndARitualGroupWithItsRankFirst_AreRead()
    {
        var lines = StatLines().ToList();
        lines[12] = L("Innate Arcane Spells DC 20, attack +12; 2nd zap bolt (×2); Cantrips", "Innate Arcane Spells");
        lines.Insert(14, L("Rituals DC 20; 2nd glow ward, dim veil", "Rituals"));

        var casting = Assert.Single(Run(Book(lines.ToArray())).Parsed).Creature!.Spellcasting;

        Assert.Contains(casting, c => (c.Tradition, c.Kind) == ("arcane", "innate"));
        var ritual = Assert.Single(casting, c => c.Kind == "ritual");
        Assert.Equal(new[] { (2, "glow ward"), (2, "dim veil") }, ritual.Ranks.SelectMany(r => r.Spells.Select(s => (r.Rank, s.Name))).ToArray());
    }

    /// <summary>"(..., and see X)" in an ability's parenthetical sends the reader to another ability: kept as text, not a trait.</summary>
    [Fact]
    public void APointerToAnotherAbility_IsTextNotATrait()
    {
        var lines = StatLines().ToList();
        lines[14] = L("Burst [two-actions] (fire, and see glow shield) The wisp bursts.", "Burst");

        var burst = Assert.Single(Run(Book(lines.ToArray())).Parsed).Features[2];

        Assert.Equal(new[] { "fire" }, burst.Traits);
        Assert.StartsWith("(see glow shield)", burst.Render());
    }

    /// <summary>A note after the Perception bonus is kept first, as text; a comma before anything but a sense's lowercase name fails.</summary>
    [Fact]
    public void APerceptionNote_IsKeptFirst_AndACommaBeforeJunkFails()
    {
        var lines = StatLines().ToList();
        lines[0] = L("Perception +9 (+2 to spot wisps); darkvision", "Perception");
        var wisp = Assert.Single(Run(Book(lines.ToArray())).Parsed);
        Assert.Equal("(+2 to spot wisps); darkvision", Assert.Single(wisp.Extracted, x => x.Label == "senses").Text);

        lines[0] = L("Perception +9, Darkvision", "Perception");
        Assert.Contains("Perception line", Assert.Throws<DegreesException>(() => Run(Book(lines.ToArray()))).Message);
    }

    /// <summary>A run of capital words inside a lowercase sentence of a creature's paragraph (a picture's label on the same line) is taken out and counted.</summary>
    [Fact]
    public void PictureLabelWordsInsideAParagraph_AreTakenOut()
    {
        EntriesStage.TakeRepairs();
        var blocks = Book(StatLines());
        blocks[5] = Plain("rules", 590, 1, "A small spark GLOWING WISP of a creature that hums.");

        Assert.Equal("A small spark of a creature that hums.", Assert.Single(Assert.Single(Run(blocks).Parsed).Paragraphs));
        Assert.Equal(1, EntriesStage.TakeRepairs().GetValueOrDefault("picture label words taken out of a creature's paragraph"));
    }

    /// <summary>The marks a trait list leaves at a text's start go, a lowercase opening article is capitalized, a trait list may come before a number, and a stage after a comma is its own part.</summary>
    [Fact]
    public void AbilityParts_TakeOffStrayMarks_CapitalizeAnOpening_AndCutAStageAfterAComma()
    {
        Assert.Equal("The wisp glows.", Assert.Single(EntriesStage.AbilityParts(new List<LabelledText> { new(string.Empty, ") The wisp glows.") }, new List<string>())).Text);
        Assert.Equal("The wisp glows.", Assert.Single(EntriesStage.AbilityParts(new List<LabelledText> { new(string.Empty, "the wisp glows.") }, new List<string>())).Text);

        var traits = new List<string>();
        var moan = EntriesStage.AbilityParts(new List<LabelledText> { new(string.Empty, "(auditory, mental) 30 feet. The wisp hums.") }, traits);
        Assert.Equal(new[] { "auditory", "mental" }, traits);
        Assert.Equal("30 feet. The wisp hums.", Assert.Single(moan).Text);

        var pox = EntriesStage.AbilityParts(new List<LabelledText> { new(string.Empty, "Saving Throw DC 18 Fortitude; Stage 1 sickened 1 (1 day), Stage 2 sickened 2 (1 day)") }, new List<string>());
        Assert.Equal(new[] { ("Saving Throw", "DC 18 Fortitude"), ("Stage 1", "sickened 1 (1 day)"), ("Stage 2", "sickened 2 (1 day)") }, pox.Select(p => (p.Label, p.Text)).ToArray());
    }

    /// <summary>A template's name takes the same case rule as every heading: small words stay lowercase.</summary>
    [Fact]
    public void ATemplatesName_KeepsSmallWordsLowercase()
    {
        var blocks = Book(StatLines());
        blocks.InsertRange(4, new[]
        {
            Plain("entry-header", 660, 1, "Making A Glimmerkin"),
            Plain("rules", 655, 1, "Raise the creature's level by 1."),
            Plain("block-header", 650, 1, "Glimmerkin Abilities"),
            Plain("rules", 645, 1, "A glimmerkin gains the following ability."),
            B("body", 640, 1, L("Glow The creature glows.", "Glow")),
        });

        Assert.Equal("Making a Glimmerkin", Assert.Single(Run(blocks, "category: Creatures, ").Parsed, e => e.Type == "rule").Name);
    }
}
