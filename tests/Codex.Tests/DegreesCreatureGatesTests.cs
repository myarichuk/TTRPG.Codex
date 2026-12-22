using System.Text;
using Codex.ContentImport.Degrees;
using Codex.ContentImport.Pdf;

namespace Codex.Tests;

/// <summary>
/// MC-2d: the creature gates of the monster book's import over invented input (every word, name and sentence is made up): the description rule's setting sentences, the universal-ability ids a
/// stat block's ability or Strike rider names, and a book reference that wraps from one line to the next.
/// </summary>
public class DegreesCreatureGatesTests
{
    // How often the invented book writes each word in lowercase.
    private static readonly Dictionary<string, int> Lower = new(StringComparer.Ordinal)
    {
        ["river"] = 5, ["giants"] = 4, ["glimmer"] = 1, ["lake"] = 7, ["moth"] = 6,
    };

    [Fact]
    public void ASentenceWithACapitalizedWordTheBookRarelyWritesInLowercase_IsSettingText_ButTheCreaturesOwnNameIsNot()
    {
        var setting = ImportPipeline.SettingSentences(
            "Glass moths drink from the River at dusk. They nest near the Lake of Zorvath. A Glass moth glows when it is afraid.",
            Lower, new[] { "glass", "moth" });

        Assert.Equal(new[] { false, true, false }, setting);
    }

    [Fact]
    public void AWordOnTheDenylist_MakesItsSentenceSettingText_EvenWhenTheBookWritesItInLowercase()
    {
        var setting = ImportPipeline.SettingSentences("Moths gather where the Giants sleep. Moths avoid the river.", Lower, new[] { "moth" }, w => w == "giants");

        Assert.Equal(new[] { true, false }, setting);
    }

    [Fact]
    public void TheNameTheCreatureDoesNotShipUnder_InAnyCaseAndEitherNumber_MakesItsSentenceSettingText()
    {
        // The heading was "Vrellik (Glass Moth)": the creature ships as the glass moth, so its coined half may not reach the pack, even in lowercase or as a plural.
        var setting = ImportPipeline.SettingSentences(
            "Vrelliks are glass moths. A swarm of vrelliks fills the cave. Glass moths shine. Their wings ring like a vrellik bell.",
            Lower, new[] { "glass", "moth" }, coined: new[] { "vrellik" });

        Assert.Equal(new[] { true, true, false, true }, setting);
    }

    [Fact]
    public void TwoCapitalizedWordsInARow_ThatTheDenylistHoldsAsAPair_MakeTheirSentenceSettingText()
    {
        var setting = ImportPipeline.SettingSentences(
            "Glass moths hatch in the Lake Moth caves. They fly to the River Moth only to die.",
            Lower, new[] { "glass" }, deniedPair: (a, b) => a == "lake" && b == "moth");

        Assert.Equal(new[] { true, false }, setting);
    }

    [Fact]
    public void AnAbilitysId_IsItsSlug_OrTheSlugWithTheTypesSuffix_OrTheOneCombinedEntryThatListsIt()
    {
        var ids = new HashSet<string>(StringComparer.Ordinal) { "test-sting", "test-aura" + ImportPipeline.CreatureAbilityIdSuffix, "greater-test-hold-greater-test-shove-or-greater-test-pull" };

        Assert.Equal("test-sting", ImportPipeline.AbilityId(ids, "Test Sting"));
        Assert.Equal("test-aura-creature-ability", ImportPipeline.AbilityId(ids, "Test Aura"));
        Assert.Equal("greater-test-hold-greater-test-shove-or-greater-test-pull", ImportPipeline.AbilityId(ids, "Greater Test Shove"));
        // One word of a combined entry is not enough to name it, and a name nothing ships is no link.
        Assert.Null(ImportPipeline.AbilityId(ids, "Greater"));
        Assert.Null(ImportPipeline.AbilityId(ids, "Test Bite"));
    }

    [Fact]
    public void ABookReference_IsTakenOutOfTheJoinedText_WhereALineBreakHadSplitIt()
    {
        // Each line alone does not hold the whole reference; the joined text does.
        Assert.Equal("attempts to counteract (Sample", EntriesStage.DropBookRefs("attempts to counteract (Sample"));
        Assert.Equal("attempts to counteract the light (DC 20).", EntriesStage.DropBookRefs("attempts to counteract (Sample Guide 12) the light (DC 20)."));
    }


    [Fact]
    public void AWordAnEarlierBooksPackShips_IsReadForTheLaterPack_ButThePacksOwnWordsAreNot()
    {
        var root = Path.Combine(Path.GetTempPath(), "codex-earlier-pack-" + Guid.NewGuid().ToString("N"));
        try
        {
            var earlier = Directory.CreateDirectory(Path.Combine(root, ImportPipeline.GeneratedPacks[0], "rules")).FullName;
            File.WriteAllText(Path.Combine(earlier, "rules.yaml"), "- id: lantern-step\n  name: Lantern Step\n  description: A Lantern Step moves you.\n");
            // The earlier pack's manifest and import report are not entry files: a credit-line word stays hashed for the later book.
            File.WriteAllText(Path.Combine(Path.GetDirectoryName(earlier)!, PackEmitter.ManifestFile), "id: sample\ncredits: Quorlan Press Inc license\n");
            File.WriteAllText(Path.Combine(Path.GetDirectoryName(earlier)!, PackEmitter.ReportFile), "- chapter: Velmira Notes\n");
            var later = Directory.CreateDirectory(Path.Combine(root, ImportPipeline.GeneratedPacks[1], "creatures")).FullName;
            File.WriteAllText(Path.Combine(later, "creatures.yaml"), "- id: zorvane\n  name: Zorvane\n");
            var laterPack = Path.GetDirectoryName(later)!;

            // The later pack reads the earlier pack's words and pairs; its own name stays checkable.
            var words = ImportPipeline.EarlierPackWords(laterPack);
            Assert.Contains("lantern", words);
            Assert.Contains("step", words);
            Assert.DoesNotContain("zorvane", words);
            Assert.DoesNotContain("quorlan", words);
            Assert.DoesNotContain("license", words);
            Assert.DoesNotContain("velmira", words);
            Assert.Contains(("lantern", "step"), ImportPipeline.EarlierPackPairs(laterPack));
            Assert.DoesNotContain(("quorlan", "press"), ImportPipeline.EarlierPackPairs(laterPack));

            // The first pack has no earlier pack, and a folder that is no generated pack reads nothing.
            Assert.Empty(ImportPipeline.EarlierPackWords(Path.GetDirectoryName(earlier)));
            Assert.Empty(ImportPipeline.EarlierPackPairs(Path.GetDirectoryName(earlier)));
            Assert.Empty(ImportPipeline.EarlierPackWords(Path.Combine(root, "homebrew")));
            Assert.Empty(ImportPipeline.EarlierPackWords(null));

            // A fresh run may drop a removed word's form that the earlier pack ships (its own book's files keep it), but not the form it does not ship, nor the later pack's coined word.
            var redacted = ((IReadOnlyList<string>)new[] { "lantern", "zorvane" }, (IReadOnlyList<string>)Array.Empty<string>());
            var kept = ImportPipeline.NeverDropped(redacted, new HashSet<string>(StringComparer.Ordinal), laterPack);
            Assert.DoesNotContain(Denylist.Hash("lantern"), kept);
            Assert.Contains(Denylist.Hash("lanterns"), kept);
            Assert.Contains(Denylist.Hash("zorvane"), kept);

            // A fresh run may drop a pair the earlier pack says (the pair list leaves it off), so the review counts it as explained; without the later pack, nothing explains it.
            var noBlocks = new BlocksResult(new List<Block>(), 0, 0, 0, new Dictionary<string, int>(), new List<int>(), new List<Block>(), new List<int>());
            var noWords = Array.Empty<string>();
            Assert.Contains(Denylist.PairHash("lantern", "step"), ImportPipeline.ExplainedPairs(noBlocks, Array.Empty<TakenRange>(), null, noWords, null, laterPack));
            Assert.DoesNotContain(Denylist.PairHash("lantern", "step"), ImportPipeline.ExplainedPairs(noBlocks, Array.Empty<TakenRange>(), null, noWords));
            Assert.DoesNotContain(Denylist.PairHash("zorvane", "lantern"), ImportPipeline.ExplainedPairs(noBlocks, Array.Empty<TakenRange>(), null, noWords, null, laterPack));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void AReservedNamesWord_ThatAnEarlierPackShips_IsLeftOff_AndItsOtherWordsStayReservedWithTheirPlurals()
    {
        var earlier = new HashSet<string>(StringComparer.Ordinal) { "lantern" };

        var reserved = ImportPipeline.ReservedForms(new[] { "zorvane", "lantern" }, earlier);

        Assert.Equal(new[] { "zorvane", "zorvanes", "zorvanees", "lanterns", "lanternes" }, reserved);
    }

    [Fact]
    public void AReservedNamesForm_ThatTheBooksCommonWordListHolds_IsNotReserved_AndTheNamesCoinedWordsStayReserved()
    {
        var common = new HashSet<string>(StringComparer.Ordinal) { "wheels", "spoke" };

        var reserved = ImportPipeline.ReservedForms(new[] { "zorvane", "wheel", "spoke" }, new HashSet<string>(StringComparer.Ordinal), common);

        // "wheels" is common, so only its other forms stay; "spoke" is common, so only its plurals stay; the coined word keeps every form.
        Assert.Equal(new[] { "zorvane", "zorvanes", "zorvanees", "wheel", "wheeles", "spokes", "spokees" }, reserved);
    }

    private static ParsedEntry Creature(string name, string text, params string[] keys)
    {
        var parts = new CreatureParts();
        parts.TableKeys.AddRange(keys);
        var feature = new ClassFeature { Name = "Glow" };
        feature.Parts.Add(new LabelledText(string.Empty, text));
        return new ParsedEntry { Id = name.ToLowerInvariant().Replace(' ', '-'), Type = "creature", Name = name, Creature = parts, Features = { feature } };
    }

    [Fact]
    public void ACoinedHeadingTerm_InAbilityText_IsSaidByTheCreaturesShippedName_WholeTermsFirst_WithItsArticleAndNumber()
    {
        var wisp = Creature("Ember Wisp", "A zorvane-kel glows. Zorvane-kels flicker, and an ulmrot's light fades.", "zorvane-kel", "zorvane-kel (ember wisp)", "ember wisp");
        var moth = Creature("Ash Moth", "The moth eats.", "ulmrot", "ulmrot (ash moth)", "ash moth");

        var said = ImportPipeline.SayOwnCoinedNamesPlainly(new[] { wisp, moth });

        Assert.Equal(3, said);
        Assert.Equal("An ember wisp glows. Ember wisps flicker, and an ash moth's light fades.", Assert.Single(wisp.Features[0].Parts).Text);
        Assert.Equal("The moth eats.", Assert.Single(moth.Features[0].Parts).Text);
    }

    /// <summary>
    /// The kind word the book put after a coined name ("a zorvanus wisp") is not said twice, the Latin plural ("zorvani") is said as the plain plural, and the creature's Strike riders,
    /// Strikes and items say the plain name as its ability text does.
    /// </summary>
    [Fact]
    public void ACoinedTerm_SwallowsTheKindWordAfterIt_SaysItsLatinPlural_AndIsSaidInRidersAndItems()
    {
        var wisp = Creature("Ember Wisp", "A zorvanus wisp glows. Two zorvani flicker.", "zorvanus", "zorvanus (ember wisp)", "ember wisp");
        wisp.Creature!.Riders.Add("zorvanus venom");
        wisp.Raw.Add(new LabelledText("strikes", "riders: [\"zorvanus venom\"]"));
        wisp.Extracted.Add(new LabelledText("items", "zorvanus lantern"));

        var said = ImportPipeline.SayOwnCoinedNamesPlainly(new[] { wisp });

        Assert.Equal(5, said);
        Assert.Equal(1, ImportPipeline.LastKindWordsSwallowed);
        Assert.Equal("An ember wisp glows. Two ember wisps flicker.", Assert.Single(wisp.Features[0].Parts).Text);
        Assert.Equal("ember wisp venom", Assert.Single(wisp.Creature.Riders));
        Assert.Equal("riders: [\"ember wisp venom\"]", Assert.Single(wisp.Raw).Text);
        Assert.Equal("ember wisp lantern", Assert.Single(wisp.Extracted).Text);
    }

    [Fact]
    public void ACoinedTermTwoCreaturesShare_IsLeftForTheRows()
    {
        var a = Creature("Ember Wisp", "A quillon burns.", "quillon (ember wisp)", "quillon", "ember wisp");
        var b = Creature("Ash Moth", "A quillon flies.", "quillon (ash moth)", "quillon", "ash moth");

        // Each heading's whole "x (y)" key has its plain half in it, so only the shared coined word is a term, and it names two creatures.
        Assert.Equal(0, ImportPipeline.SayOwnCoinedNamesPlainly(new[] { a, b }));
        Assert.Equal("A quillon burns.", Assert.Single(a.Features[0].Parts).Text);
    }

    [Fact]
    public void TheSettingTextTheRunDrops_IsLeftOutText_SoItsNamesAndPairsAreHashed()
    {
        const string text = "Glass moths drink from the river at dusk. They nest near Lake Zorvath. A glass moth glows when it is afraid. Glass moths shine.";
        var moth = Creature("Glass Moth", "The moth eats.", "glass moth");
        moth.Paragraphs.Add(text);
        moth.Parts.Add(new LabelledText(string.Empty, text));
        var removed = new List<string>();

        var (dropped, cut) = ImportPipeline.DropSettingDescriptions(new[] { moth }, Lower, removed: removed);

        // One sentence of four is setting text: it is cut, and the run hands it on as dropped text.
        Assert.Equal((0, 1), (dropped, cut));
        Assert.Equal(new[] { "They nest near Lake Zorvath." }, removed);

        // The denylist command reads that text as left out: its coined word and its pair of capitals are hashed; without it, nothing is.
        var noBlocks = new BlocksResult(new List<Block>(), 0, 0, 0, new Dictionary<string, int>(), new List<int>(), new List<Block>(), new List<int>());
        var none = new HashSet<string>(StringComparer.Ordinal);
        var words = ImportPipeline.DenylistWords(noBlocks, Array.Empty<TakenRange>(), none, droppedText: removed).Words;
        Assert.Contains("zorvath", words);
        Assert.DoesNotContain("zorvath", ImportPipeline.DenylistWords(noBlocks, Array.Empty<TakenRange>(), none).Words);
        var pair = Denylist.PairHash("lake", "zorvath");
        Assert.Contains(pair, ImportPipeline.DenylistPairs(noBlocks, Array.Empty<TakenRange>(), null, Array.Empty<string>(), droppedText: removed));
        Assert.DoesNotContain(pair, ImportPipeline.DenylistPairs(noBlocks, Array.Empty<TakenRange>(), null, Array.Empty<string>()));
    }

    [Fact]
    public void APagePointerInAnAbilitysParenthetical_IsNoTrait()
    {
        // A universal ability printed with the page its rules are on: the pointer is taken out, real traits stay.
        Assert.Empty(EntriesStage.AbilityTraitKeys("page 12"));
        Assert.Equal(new[] { "aura", "mental" }, EntriesStage.AbilityTraitKeys("aura, mental, page 301"));
        Assert.Equal(new[] { "rare" }, EntriesStage.AbilityTraitKeys("rare"));
    }

    [Fact]
    public void ALoreOrASenseWhoseNameADenylistHolds_IsLeftOut()
    {
        // Invented names: a plane called Vorrim, and a pair Glimmer Deep whose words alone are not denied.
        bool Word(string w) => w == "vorrim";
        bool Pair(string a, string b) => (a, b) == ("glimmer", "deep");

        Assert.True(EntriesStage.IsDeniedLoreSubject("Vorrim", Word, Pair));
        Assert.True(EntriesStage.IsDeniedLoreSubject("Glimmer Deep", Word, Pair));
        Assert.False(EntriesStage.IsDeniedLoreSubject("Mining", Word, Pair));
        Assert.False(EntriesStage.IsDeniedLoreSubject("Fortune-Telling", Word, Pair));

        var (kept, dropped) = EntriesStage.WithoutDeniedSenses("darkvision, vorrimsight (imprecise) 30 feet, scent (imprecise) 60 feet", s => s.StartsWith("vorrimsight", StringComparison.Ordinal));
        Assert.Equal(("darkvision, scent (imprecise) 60 feet", 1), (kept, dropped));
        Assert.Equal(("darkvision", 0), EntriesStage.WithoutDeniedSenses("darkvision", _ => false));
    }

    [Fact]
    public void AStrikeRiderNamingARenamedAbility_SaysThePlainName()
    {
        var strikes = new StringBuilder("\n      - { name: \"jaws\", riders: [\"glimmerpox\"] }\n      - { name: \"claw\", riders: [\"grab\"] }\n      - { name: \"tail\", riders: [\"vorrim venom\"] }");
        var abilities = new List<ClassFeature> { new() { Name = "Disease", BookName = "Glimmerpox" }, new() { Name = "Grab" }, new() { Name = "Venom", BookName = "Vorrim Venom" } };
        var riders = new List<string> { "glimmerpox", "grab", "vorrim venom" };

        EntriesStage.RenameRiders(strikes, abilities, riders);

        Assert.Equal("\n      - { name: \"jaws\", riders: [\"disease\"] }\n      - { name: \"claw\", riders: [\"grab\"] }\n      - { name: \"tail\", riders: [\"venom\"] }", strikes.ToString());
        Assert.Equal(new[] { "disease", "grab", "venom" }, riders);
    }

    [Fact]
    public void AKeyNamingAnAbilityAsTheShippedNameSaysIt_RenamesItAfterThatStep_AndItsRider()
    {
        var row = new TakeRow { Chapter = "beasts" };
        row.FeatureNames[Denylist.Hash("glow moth venom")] = "Venom";
        var moth = new ParsedEntry { Id = "glow-moth", Type = "creature", Chapter = "beasts", Name = "Glow Moth", Creature = new CreatureParts() };
        moth.Features.Add(new ClassFeature { Name = "Glow Moth Venom" });
        moth.Features.Add(new ClassFeature { Name = "Wing Buffet" });
        moth.Raw.Add(new LabelledText("strikes", "\n      - { name: \"jaws\", riders: [\"glow moth venom\"] }"));
        moth.Creature.Riders.Add("glow moth venom");
        var other = new ParsedEntry { Id = "glow-wisp", Type = "creature", Chapter = "spirits", Name = "Glow Wisp" };
        other.Features.Add(new ClassFeature { Name = "Glow Moth Venom" });

        ImportPipeline.RenameSaidAbilities(new[] { moth, other }, new[] { row });

        Assert.Equal(("Venom", "Glow Moth Venom"), (moth.Features[0].Name, moth.Features[0].BookName));
        Assert.Null(moth.Features[1].BookName);
        Assert.Equal("\n      - { name: \"jaws\", riders: [\"venom\"] }", moth.Raw[0].Text);
        Assert.Equal(new[] { "venom" }, moth.Creature.Riders);
        Assert.Equal("Glow Moth Venom", other.Features[0].Name); // another row's creature keeps its name
    }

    [Theory]
    [InlineData("Glowing Roosts", "Glow Moth", "Glow Moth", true)]   // the family's one creature: a heading with no word of its name is lore
    [InlineData("Glow Moth", "Glow Moth", "Glow Moth", false)]       // the creature's own heading
    [InlineData("Ember Roosts", "Moth", "Glow Moth", false)]          // a family of several creatures: the heading may be the creature's own
    [InlineData(null, "Glow Moth", "Glow Moth", false)]
    public void AHeadingOverTheFamilysOneCreature_ThatSaysNoWordOfItsName_IsLore(string? heading, string family, string title, bool lore) =>
        Assert.Equal(lore, EntriesStage.IsLoreHeading(heading, family, title));

    [Fact]
    public void NeverDropped_LeavesOffAReservedNamesCommonForm()
    {
        var redacted = ((IReadOnlyList<string>)Array.Empty<string>(), (IReadOnlyList<string>)new[] { "zorvane", "wheel" });
        var common = new HashSet<string>(StringComparer.Ordinal) { "wheels" };

        var kept = ImportPipeline.NeverDropped(redacted, new HashSet<string>(StringComparer.Ordinal), null, common);

        Assert.DoesNotContain(Denylist.Hash("wheels"), kept);
        Assert.Contains(Denylist.Hash("wheel"), kept);
        Assert.Contains(Denylist.Hash("zorvane"), kept);
    }
}
