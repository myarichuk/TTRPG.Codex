using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Codex.ContentImport.Degrees;

/// <summary>One stat block as the <c>statblocks</c> scan finds it: the family heading and the creature heading above it, its title line, its trait lines, the creature's own paragraph and its lines.</summary>
public sealed class StatBlockUnit
{
    public string? Family { get; set; }

    /// <summary>The creature's heading in the entry-header font, as printed, or null when the stat block has none (a family of one stat block).</summary>
    public string? Heading { get; set; }

    public Block Title { get; set; } = null!;
    public string TitleName { get; set; } = string.Empty;
    public int Level { get; set; }
    public List<Block> Tags { get; } = new();

    /// <summary>The rules-font blocks between the creature's heading and its title line: its own paragraph (Q9).</summary>
    public List<Block> Description { get; } = new();

    public List<Block> Body { get; } = new();
}

/// <summary>What the <c>statblocks</c> scan read in one range: the stat blocks, the blocks read past (family lore, sidebars, picture labels) and the counts the run compares.</summary>
public sealed record StatBlockScan(List<StatBlockUnit> Units, List<Block> ReadPast, int Families, int Headings, int Sidebars, int ArtLabels, int Subheadings, int Others, int Orphans = 0);

/// <summary>The parts of a creature that need the shipped entries to resolve (languages, trait keys, spells): kept beside the entry until <see cref="ImportPipeline.ResolveCreatures"/> writes them.</summary>
public sealed class CreatureParts
{
    public List<string> Languages { get; } = new();
    public int LanguageNotes { get; set; }
    public List<CreatureSpellcasting> Spellcasting { get; } = new();

    /// <summary>The language ids the resolution kept (checked again after redaction).</summary>
    public List<string> LinkedLanguages { get; set; } = new();

    /// <summary>The spell ids the resolution linked (checked again after redaction).</summary>
    public List<string> LinkedSpells { get; } = new();

    /// <summary>The book references reading this stat block took out (see <see cref="EntriesStage.DropBookRefs"/>).</summary>
    public int BookRefs { get; set; }

    /// <summary>The number of book references the stat block's row pins (<see cref="TakeRow.BookRefs"/>).</summary>
    public int RowBookRefs { get; set; }

    /// <summary>The riders of the creature's Strikes, as printed (a rider that names an ability must resolve, see <see cref="ImportPipeline.ResolveCreatures"/>).</summary>
    public List<string> Riders { get; } = new();

    /// <summary>The names the level table may list the stat block under, in lowercase: its title line, its heading and each half of an "A (B)" heading. Held in memory only.</summary>
    public List<string> TableKeys { get; } = new();

    /// <summary>Lines of a picture's label inside the stat block's lines, left out.</summary>
    public int PictureLabels { get; set; }

    /// <summary>The level its title line prints.</summary>
    public int Level { get; set; }
}

public sealed record CreatureSpell(string Name, int? Uses, string? Note);

public sealed record CreatureRank(int Rank, bool Cantrips, bool Constant, List<CreatureSpell> Spells, int? Slots = null);

public sealed record CreatureSpellcasting(string Tradition, string Kind, int? Dc, int? Attack, List<CreatureRank> Ranks, int? FocusPoints = null);

public static partial class EntriesStage
{
    /// <summary>A stat block's title line: the name in capitals, then the kind word and the level (a minus is an en dash in the book).</summary>
    private static readonly Regex StatTitle = new(@"^(?<name>[A-Z][A-Z0-9'’ ,()-]*?)\s+CREATURE\s+(?<level>[-–]?\d+)$", RegexOptions.CultureInvariant);

    /// <summary>The title line of an item's or a hazard's stat block among the creatures (Q6).</summary>
    private static readonly Regex OtherTitle = new(@"^[A-Z][A-Z0-9'’ ,()-]*?\s+(?:ITEM|HAZARD)\s+\d+\+?$", RegexOptions.CultureInvariant);

    private static readonly Regex SpellHeading = new(@"^(?<tradition>Arcane|Divine|Occult|Primal) (?<kind>Innate|Prepared|Spontaneous|Focus) Spells$", RegexOptions.CultureInvariant);

    private static readonly Regex RankLabel = new(@"^(?:\d+(?:st|nd|rd|th)\b|Cantrips\b|Constant\b|\()", RegexOptions.CultureInvariant);

    /// <summary>The labels of a stat block's lines, in the book's order (a Strike line and a spellcasting line repeat, after the speed).</summary>
    private static readonly string[] StatOrder = { "Perception", "Languages", "Skills", "Str", "Items", "AC", "HP", "Speed" };

    /// <summary>A labelled line's place in the order (languages and skills share one: the book prints them either way round), or -1 for any other label.</summary>
    private static int StatRank(string label) => label switch
    {
        "Perception" => 0,
        "Languages" or "Skills" => 1,
        "Str" => 2,
        "Items" => 3,
        "AC" => 4,
        "HP" => 5,
        "Speed" => 6,
        _ => -1,
    };

    /// <summary>A line of capital letters alone (no digit, no lowercase letter): a picture's label set into a stat block's lines.</summary>
    private static readonly Regex PictureLabelLine = new(@"^[A-Z][A-Z’' -]{2,}$", RegexOptions.CultureInvariant);

    private static readonly HashSet<string> HitPointParts = new(StringComparer.Ordinal) { "Immunities", "Weaknesses", "Resistances" };


    /// <summary>
    /// A reference to a book by its title and a page, in parentheses or after a semicolon inside them: a title is a mark of that book, so it goes, as the page does. The pattern cannot know every title
    /// without typing one into the code, so it takes one to three capitalized words and a number, never a group with the word DC (a check's DC has that shape too). What it takes is counted per stat
    /// block, and the row pins the total in <see cref="TakeRow.BookRefs"/>, so a change in what it takes fails the run.
    /// </summary>
    private static readonly Regex BookRef = new(@"(?:\s*\((?![^)]*\bDC\b)(?:[A-Z][A-Za-z]+ ){1,3}\d+\))|(?:;\s*(?![^)]*\bDC\b)(?:[A-Z][A-Za-z]+ ){1,3}\d+(?=\)))", RegexOptions.CultureInvariant);

    [ThreadStatic]
    private static int bookRefsDropped;

    private static readonly Lazy<Func<string, bool>> DeniedWords = new(() => Denylist.Embedded().Contains);
    private static readonly Lazy<Func<string, bool>> DeniedPairs = new(() => Denylist.EmbeddedPairs().Contains);

    [ThreadStatic]
    private static List<string>? loreSkillsDropped;

    [ThreadStatic]
    private static int sensesDropped;

    /// <summary>How many senses were taken out because a denylist holds their name, since the counter was last read; reading it resets it.</summary>
    public static int TakeSensesDropped()
    {
        var n = sensesDropped;
        sensesDropped = 0;
        return n;
    }

    /// <summary>The subjects of the Lore skill rows dropped because a denylist holds them, since the list was last read; reading it resets it.</summary>
    public static List<string> TakeLoreSkillsDropped()
    {
        var list = loreSkillsDropped ?? new List<string>();
        loreSkillsDropped = null;
        return list;
    }

    /// <summary>Whether a Lore's subject (the words before "Lore") has a word or a pair of capitalized words that a denylist holds: such a subject is a name the pack may not say.</summary>
    public static bool IsDeniedLoreSubject(string subject, Func<string, bool> deniedWord, Func<string, string, bool> deniedPair) =>
        PackWordCheck.Words(subject).Any(w => deniedWord(w.ToLowerInvariant())) || PackWordCheck.CapitalPairs(subject).Any(p => deniedPair(p.First, p.Second));

    /// <summary>A stat block's senses (comma-separated, as printed) less those <paramref name="denied"/> holds, with how many it took out.</summary>
    public static (string Kept, int Dropped) WithoutDeniedSenses(string senses, Func<string, bool> denied)
    {
        var list = SplitTop(senses, ", ").ToList();
        var kept = list.Where(s => !denied(s)).ToList();
        return (string.Join(", ", kept), list.Count - kept.Count);
    }

    /// <summary>
    /// Rewrites the Strike riders (quoted in the strikes YAML as a slug or as printed, in lowercase) that name an ability a featureNames key said in plain words, so the rider
    /// says the plain name too; the creature's rider list (which the rider check reads) is rewritten the same way.
    /// </summary>
    public static void RenameRiders(StringBuilder strikes, IEnumerable<ClassFeature> abilities, List<string>? riders = null)
    {
        foreach (var renamed in abilities.Where(a => a.BookName != null))
        {
            strikes.Replace("\"" + Slug(renamed.BookName!) + "\"", "\"" + Slug(renamed.Name) + "\"");
            strikes.Replace("\"" + renamed.BookName!.ToLowerInvariant() + "\"", "\"" + renamed.Name.ToLowerInvariant() + "\"");
            if (riders == null)
            {
                continue;
            }

            for (var i = 0; i < riders.Count; i++)
            {
                if (Slug(riders[i]) == Slug(renamed.BookName!))
                {
                    riders[i] = char.IsUpper(riders[i][0]) ? renamed.Name : renamed.Name.ToLowerInvariant();
                }
            }
        }
    }

    /// <summary>
    /// A line that opens an ability whose action icon the page sets as text ("Name [1 action] ..."), so the line's bold label may be missing or be a later word (a "Frequency"):
    /// the words before the icon are the ability's name. The icon text is said as the icon key the ability reader knows.
    /// </summary>
    private static readonly Regex GlyphHeader = new(@"^(?<name>[A-Z][A-Za-z'’-]*(?: [A-Za-z'’-]+){0,4}) (?<glyph>\[(?:1 action|2 actions|3 actions|reaction|free action|one-action|two-actions|three-actions|free-action)\])", RegexOptions.CultureInvariant);

    /// <summary>
    /// The labels of an affliction's parts (its saving throw, onset, maximum duration and stages), and their halves where a label wraps from one line to the next. Inside an ability they
    /// are the ability's text, never a new ability.
    /// </summary>
    private static readonly Regex AfflictionLabel = new(@"^(?:Saving Throw|Onset|Maximum Duration|Stage \d+)$", RegexOptions.CultureInvariant);

    /// <summary>An affliction's labels in its joined text: where each labelled part starts (at the text's start or after a semicolon).</summary>
    private static readonly Regex AfflictionPart = new(@"(?:^|(?<=[;.])\s+)(?<label>Saving Throw|Onset|Maximum Duration|Stage \d+)\.?\s+", RegexOptions.CultureInvariant);

    /// <summary>A lead label at an ability's text start that the line's bold runs did not mark ("Trigger ...", "Requirement ..."): it opens a labelled part all the same.</summary>
    private static readonly Regex LeadLabel = new(@"^(?<label>Trigger|Requirements?|Frequency|Effect)\s+(?=\S)", RegexOptions.CultureInvariant);

    /// <summary>The counts of the stat-block reader's repairs since they were last read (ability headers set with an icon as text, affliction labels kept in their ability, ...).</summary>
    [ThreadStatic]
    private static Dictionary<string, int>? repairs;

    private static void Repaired(string what) => (repairs ??= new Dictionary<string, int>(StringComparer.Ordinal))[what] = repairs.GetValueOrDefault(what) + 1;

    /// <summary>The stat-block reader's repair counts since they were last read; reading them resets them.</summary>
    public static Dictionary<string, int> TakeRepairs()
    {
        var r = repairs ?? new Dictionary<string, int>(StringComparer.Ordinal);
        repairs = null;
        return r;
    }

    /// <summary>The running headers a stat block's page may print: its family's, heading's and title line's names in capitals (three letters or more).</summary>
    private static IEnumerable<string> RunningHeaders(StatBlockUnit unit) =>
        new[] { unit.Family, unit.Heading, unit.TitleName }.Where(n => n is { Length: >= 3 }).Select(n => n!.ToUpperInvariant()).Distinct(StringComparer.Ordinal);

    private static readonly Regex PagePointer = new(@"^page \d+$", RegexOptions.CultureInvariant);

    /// <summary>The ability parentheticals that were a pointer to a page of the book ("page 12", where a universal ability's rules are), not traits: taken out, and counted per run.</summary>
    [ThreadStatic]
    private static int pagePointersDropped;

    /// <summary>How many page pointers <see cref="AbilityTraitKeys"/> has taken out since the counter was last read; reading it resets it.</summary>
    public static int TakePagePointersDropped()
    {
        var n = pagePointersDropped;
        pagePointersDropped = 0;
        return n;
    }

    /// <summary>The trait keys of an ability's parenthetical (its comma-separated list), less a pointer to a page of the book, which is no trait (each one counted).</summary>
    public static List<string> AbilityTraitKeys(string inner)
    {
        var parts = inner.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var pages = parts.Count(p => PagePointer.IsMatch(p));
        pagePointersDropped += pages;
        return parts.Where(p => !PagePointer.IsMatch(p)).Select(StatTraitKey).ToList();
    }

    /// <summary>
    /// A pointer to a page or a sidebar of this book ("(page 12)", "(see sidebar on page 12)", "(see sidebar)"), as a whole parenthetical: the pack has no pages, so it goes.
    /// </summary>
    private static readonly Regex WholePagePointer = new(@"\s*\((?:see )?(?:(?:the )?sidebar(?: on page \d+)?|page \d+)\)", RegexOptions.CultureInvariant);

    /// <summary>The same pointer as the last part of a parenthetical ("(Medium, 2d12; page 12)", "(6 doses, page 12)"): it goes with the separator before it.</summary>
    private static readonly Regex TrailingPagePointer = new(@"[;,]\s*(?:see )?(?:(?:the )?sidebar(?: on page \d+)?|page \d+)(?=\))", RegexOptions.CultureInvariant);

    /// <summary>The same pointer as the first part of a parenthetical ("(page 12; deactivated by fire)"): it goes with the separator after it.</summary>
    private static readonly Regex LeadingPagePointer = new(@"(?<=\()(?:see )?(?:(?:the )?sidebar(?: on page \d+)?|page \d+)[;,]\s*", RegexOptions.CultureInvariant);

    /// <summary>
    /// The text without its book references (see <see cref="BookRef"/>) and its pointers to a page or a sidebar of this book (see <see cref="WholePagePointer"/>), each counted: the row
    /// pins the total, so a change in what the patterns take fails the run.
    /// </summary>
    public static string DropBookRefs(string text)
    {
        string Count(Match _)
        {
            bookRefsDropped++;
            return string.Empty;
        }

        text = BookRef.Replace(text, Count);
        text = WholePagePointer.Replace(text, Count);
        text = TrailingPagePointer.Replace(text, Count);
        return LeadingPagePointer.Replace(text, Count);
    }

    private static readonly Regex StrikeLine = new(@"^(?:\[one-action\] )?(?<name>[^(+–\-\d][^(]*?)(?: \((?<t1>[^)]*)\))? (?<bonus>[+–-]\d+)(?: \((?<t2>[^)]*)\))?[,;]? (?:Damage (?<damage>.+)|Effect (?<effect>.+))$", RegexOptions.CultureInvariant);

    private static readonly Regex AbilityIcon = new(@"^(?<icon>\[(?:one-action|two-actions|three-actions|reaction|free-action)\])(?: to (?<to>\[(?:one-action|two-actions|three-actions)\]))?\s*", RegexOptions.CultureInvariant);

    private static readonly Regex AbilityTraits = new(@"^\((?<traits>[a-z][a-z0-9 ,'-]*)\)\s*", RegexOptions.CultureInvariant);

    /// <summary>The name and level of a block-header that is a stat block's title line, or null.</summary>
    internal static (string Name, int Level)? StatTitleOf(Block b)
    {
        if (b.Role != "block-header" || b.Lines.Count is 0 or > 2)
        {
            return null;
        }

        // The kind word and the level may sit a little off the name's baseline, so the two come as two lines.
        var m = StatTitle.Match(SpanText.Normalize(string.Join(' ', b.Lines)).Trim());
        return m.Success ? (m.Groups["name"].Value.Trim(), int.Parse(m.Groups["level"].Value.Replace('–', '-'), CultureInfo.InvariantCulture)) : null;
    }

    /// <summary>
    /// Sorts a range of the <c>statblocks</c> parser. A heading in the section font names a family; one in the entry-header font names a creature, and the rules-font text under it (up to the title line) is the
    /// creature's own paragraph; any other rules-font text is the family's lore, read past. A block-header that is a title line opens a stat block: the tag blocks right under it are its trait line and the
    /// body blocks after it, across columns and pages, its lines, up to the next heading. A block-header in the narrow column is a sidebar's title: it and every block after it in its column of its page are
    /// read past, as are the labels under a picture. A block-header in the wide column that is no title line is a sub-heading of lore, read past; an item's or a hazard's stat block is read past. A body block
    /// outside a stat block and a sidebar, or a block of another role, fails the run.
    /// </summary>
    public static StatBlockScan ScanStatBlocks(IReadOnlyList<Block> slice)
    {
        var units = new List<StatBlockUnit>();
        var readPast = new List<Block>();
        var sidebarColumns = new HashSet<(int Page, int Column)>();
        int families = 0, headings = 0, sidebars = 0, art = 0, subheadings = 0, others = 0, orphans = 0;
        var inOther = false;
        string? family = null;
        string? heading = null;
        Block? headingBlock = null;
        List<Block>? description = null;
        StatBlockUnit? open = null;

        // A heading in the entry-header font that no title line follows (a section on the family's spellcasting, its eggs, a poison's lore) names no creature: it and the text under it are read past.
        void EndOrphan()
        {
            if (heading != null && headingBlock != null)
            {
                orphans++;
                readPast.Add(headingBlock);
                readPast.AddRange(description ?? new List<Block>());
            }

            heading = null;
            headingBlock = null;
        }

        foreach (var b in slice)
        {
            if (sidebarColumns.Contains((b.Page, b.Column)) && StatTitleOf(b) == null && b.Role is not ("section" or "entry-header"))
            {
                readPast.Add(b);
                continue;
            }

            if (IsArtLabel(b))
            {
                art++;
                readPast.Add(b);
                continue;
            }

            // A sidebar that runs on from the page before has no title on this page: its first line says it is continued. It and the rest of its column are read past.
            if (b.Role == "body" && IsSidebarColumn(b) && b.Lines.Count > 0 && SpanText.Normalize(b.Lines[0]).TrimStart().StartsWith("(cont", StringComparison.Ordinal))
            {
                sidebars++;
                sidebarColumns.Add((b.Page, b.Column));
                readPast.Add(b);
                continue;
            }

            if (b.Role is "section" or "entry-header" || StatTitleOf(b) != null)
            {
                inOther = false;
            }

            switch (b.Role)
            {
                case "section":
                    EndOrphan();
                    family = HeadingName(b);
                    families++;
                    description = null;
                    open = null;
                    continue;
                case "entry-header":
                    EndOrphan();
                    heading = Clean(string.Join(' ', b.Lines));
                    headingBlock = b;
                    headings++;
                    description = new List<Block>();
                    open = null;
                    continue;
                case "block-header" when StatTitleOf(b) is { } title:
                    open = new StatBlockUnit { Family = family, Heading = heading, Title = b, TitleName = title.Name, Level = title.Level };
                    open.Description.AddRange(description ?? new List<Block>());
                    units.Add(open);
                    heading = null;
                    headingBlock = null;
                    description = null;
                    continue;
                case "block-header" when OtherTitle.IsMatch(SpanText.Normalize(string.Join(' ', b.Lines)).Trim()):
                    // An item's, a poison's or a hazard's stat block in a family's pages (Q6): its heading and the text under it are read past with it, and counted.
                    EndOrphan();
                    others++;
                    readPast.Add(b);
                    open = null;
                    description = null;
                    inOther = true;
                    continue;
                case "tag" or "body" when inOther && open == null:
                    readPast.Add(b);
                    continue;
                case "block-header" when IsSidebarColumn(b):
                    sidebars++;
                    sidebarColumns.Add((b.Page, b.Column));
                    readPast.Add(b);
                    continue;
                case "block-header":
                    // A heading in the wide column that is no title line (a note on adjusting the creature, a section of lore): it and the rules text under it are read past. It ends any open
                    // stat block, so a body block after it fails as outside one.
                    subheadings++;
                    readPast.Add(b);
                    readPast.AddRange(description ?? new List<Block>());
                    description = null;
                    open = null;
                    continue;
                case "tag" when open != null && open.Body.Count == 0:
                    open.Tags.Add(b);
                    continue;
                case "body" when open != null:
                    open.Body.Add(b);
                    continue;
                case "rules" when description != null:
                    description.Add(b);
                    continue;
                case "rules":
                    readPast.Add(b); // the family's lore
                    continue;
                default:
                    throw new DegreesException($"Stat blocks: a {b.Role} block on page {b.Page}, column {b.Column} is outside any stat block, heading or sidebar, a shape the parser does not know.");
            }
        }

        EndOrphan();
        return new StatBlockScan(units, readPast, families, headings, sidebars, art, subheadings, others, orphans);
    }

    /// <summary>The narrow sidebar column of the monster book's pages: the left one on an odd page, the right one on an even page (the row pins the gutter between them, see <see cref="TakeRow.PageGutters"/>).</summary>
    private static bool IsSidebarColumn(Block b) => b.Column == TakeRow.PageSide(b.Page);

    /// <summary>The blocks a <c>statblocks</c> range reads past (family lore, sidebars, picture labels): left-out text for the denylist.</summary>
    public static List<Block> StatBlockFlavor(List<Block> slice) => ScanStatBlocks(slice).ReadPast;

    /// <summary>The <c>statblocks</c> parser: one <c>creature</c> entry per stat block (see <see cref="ScanStatBlocks"/> and <see cref="ReadStatBlock"/>).</summary>
    private static List<ParsedEntry> ParseStatBlocks(TakenRange range, List<Block> slice, string book, HashSet<string> compounds) =>
        ScanStatBlocks(slice).Units.Select(u => ReadStatBlock(range, book, u, compounds)).ToList();

    /// <summary>
    /// The name a stat block ships under. A heading of the shape "A (B)" names the creature twice, once with the word its title line uses and once in plain words: the creature takes the other half (Q4),
    /// whichever side it is on. Otherwise the heading, or with no heading the title line in title case.
    /// </summary>
    public static string StatBlockName(StatBlockUnit unit)
    {
        var title = TitleCase(unit.TitleName);
        if (unit.Heading is not { } heading)
        {
            return title;
        }

        var m = Regex.Match(heading, @"^(?<a>[^()]+?) \((?<b>[^()]+)\)$", RegexOptions.CultureInvariant);
        if (m.Success)
        {
            var (a, b) = (m.Groups["a"].Value.Trim(), m.Groups["b"].Value.Trim());
            if (Slug(a) == Slug(title))
            {
                return b;
            }

            if (Slug(b) == Slug(title))
            {
                return a;
            }
        }

        return Slug(heading) == Slug(title) ? heading : title;
    }

    /// <summary>A title line's name in title case, as a stat block with no heading ships it.</summary>
    public static string TitleCaseOf(string titleName) => TitleCase(titleName);

    /// <summary>A YAML double-quoted string of the text.</summary>
    internal static string Quote(string text) => YamlString(text);

    /// <summary>Splits at a separator outside parentheses.</summary>
    internal static List<string> SplitTop(string text, string separator)
    {
        var parts = new List<string>();
        var depth = 0;
        var start = 0;
        for (var i = 0; i < text.Length; i++)
        {
            depth += text[i] == '(' ? 1 : text[i] == ')' ? -1 : 0;
            if (depth == 0 && string.CompareOrdinal(text, i, separator, 0, separator.Length) == 0)
            {
                parts.Add(text[start..i].Trim());
                start = i + separator.Length;
                i += separator.Length - 1;
            }
        }

        parts.Add(text[start..].Trim());
        // A doubled separator (a misprint) leaves a stray comma or semicolon at a part's end.
        return parts.Select(p => p.TrimEnd(',', ';').Trim()).Where(p => p.Length > 0).ToList();
    }

    private static int Signed(string text, string what, StatBlockUnit unit)
    {
        var t = text.Replace('–', '-').Replace('−', '-').Replace(" ", string.Empty, StringComparison.Ordinal);
        return int.TryParse(t, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n) ? n
            : throw new DegreesException($"Stat block on page {unit.Title.Page}: its {what} is not a signed number.");
    }

    /// <summary>A trait as a key: the words in lowercase joined by hyphens, without a closing "feet" (<c>reach 10 feet</c> is <c>reach-10</c>).</summary>
    internal static string StatTraitKey(string trait) => Slug(Regex.Replace(trait.Trim(), @"\s+feet$", string.Empty, RegexOptions.CultureInvariant));

    /// <summary>
    /// Reads one stat block's lines. A bold label at a line's start opens a labelled line (in the book's order: Perception, Languages, Skills, the attribute modifiers, Items, AC, HP, Speed), a Strike, a
    /// spellcasting line or an ability (any other bold run). A line with no label goes on the line before it; so does a label of an ability's text (Trigger, Effect, a degree) inside an ability, a rank inside a
    /// spellcasting line and an immunity, weakness or resistance label inside the hit points line. An ability's band is where it stands: before AC interaction, between HP and Speed defense, after Speed offense.
    /// </summary>
    private static ParsedEntry ReadStatBlock(TakenRange range, string book, StatBlockUnit unit, HashSet<string> compounds)
    {
        var name = StatBlockName(unit);
        var entry = NewEntry(range, book, name, compounds, "creature", "creatures");
        entry.Category = null;
        entry.Level = unit.Level;
        var parts = new CreatureParts { RowBookRefs = range.Row.BookRefs, Level = unit.Level };
        entry.Creature = parts;
        parts.TableKeys.Add(unit.TitleName.ToLowerInvariant());
        if (unit.Heading != null)
        {
            parts.TableKeys.Add(unit.Heading.ToLowerInvariant());
            parts.TableKeys.AddRange(unit.Heading.Split('(', ')').Select(h => h.Trim().ToLowerInvariant()).Where(h => h.Length > 0));
        }
        var refsBefore = bookRefsDropped;
        if (unit.Family != null)
        {
            entry.Extracted.Add(new LabelledText("family", unit.Family));
        }

        // The trait line: one tag block (it may wrap); each word a trait key.
        if (unit.Tags.Count != 1)
        {
            throw new DegreesException($"Stat block on page {unit.Title.Page}: {unit.Tags.Count} trait lines under its title, not one.");
        }

        entry.Traits.AddRange(Clean(string.Join(' ', unit.Tags[0].Lines)).Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => w.ToLowerInvariant()));

        // The lines: (label, text) in order, each with the infos of its lines for an ability's text.
        var lines = new List<(string Label, StringBuilder Text, List<(string Line, LineInfo Info, Block Block)> Raw)>();
        foreach (var block in unit.Body)
        {
            for (var i = 0; i < block.Lines.Count; i++)
            {
                var info = block.Info?[i] ?? new LineInfo(block.Left, block.Right, string.Empty);
                var text = DropBookRefs(SpanText.Normalize(block.Lines[i]).Trim());
                // A line of capitals alone inside a stat line is the label under a picture that the page set beside it: it is no part of the stat block.
                if (PictureLabelLine.IsMatch(text))
                {
                    parts.PictureLabels++;
                    continue;
                }

                // The page's running header (the family's name in capitals) set on the same baseline as a stat line's end is no part of it.
                if (RunningHeaders(unit).FirstOrDefault(h => text.EndsWith(" " + h, StringComparison.Ordinal)) is { } header)
                {
                    text = text[..^(header.Length + 1)].TrimEnd();
                    Repaired("running page header taken off a stat line");
                }

                var label = SpanText.Normalize(info.Label).Trim().TrimEnd(';', ',').Trim();
                // A bold run may take in what follows a label with no space before it (a minus sign): the label is the word.
                if (StatOrder.Concat(new[] { "Melee", "Ranged", "Rituals" }).FirstOrDefault(k => label.Length > k.Length && label.StartsWith(k, StringComparison.Ordinal) && !char.IsLetter(label[k.Length])) is { } known)
                {
                    label = known;
                }

                // An ability whose action icon the page set as text: the words before the icon are its name, whatever the line's bold label says.
                if (GlyphHeader.Match(text) is { Success: true } glyph && glyph.Groups["name"].Value is var glyphName
                    && !StatOrder.Contains(glyphName) && glyphName is not ("Melee" or "Ranged" or "Rituals") && !KnownLabels.Contains(glyphName.ToLowerInvariant()) && !SpellHeading.IsMatch(glyphName))
                {
                    if (label != glyphName)
                    {
                        Repaired("ability header with its icon as text");
                    }

                    label = glyphName;
                    var icon = glyph.Groups["glyph"].Value;
                    text = glyphName + " " + (Icons.ContainsKey(icon) ? icon : Icons.First(i => i.Value.Text == icon).Key) + text[glyph.Length..];
                }

                var current = lines.Count > 0 ? lines[^1].Label : null;
                var inAbility = current != null && !StatOrder.Contains(current) && current is not ("Melee" or "Ranged") && !SpellHeading.IsMatch(current) && current != "Rituals";
                // An affliction's labelled parts (its saving throw, maximum duration, stages) are its ability's text, also where a label wraps ("Saving" ending one line, "Throw" opening the next).
                var afflictionPart = inAbility && (AfflictionLabel.IsMatch(label)
                    || (label == "Throw" && lines[^1].Raw[^1].Line.TrimEnd().EndsWith(" Saving", StringComparison.Ordinal))
                    || (label == "Duration" && lines[^1].Raw[^1].Line.TrimEnd().EndsWith(" Maximum", StringComparison.Ordinal)));
                if (afflictionPart && !KnownLabels.Contains(label.ToLowerInvariant()))
                {
                    Repaired("affliction label kept in its ability");
                }
                var lastStat = lines.Select(l => StatRank(l.Label)).DefaultIfEmpty(-1).Max();
                // Inside an ability (a list of forms it takes, say), a stat label that the block has passed already, or a Strike label with no action icon after it, is the ability's text.
                var inner = inAbility && ((StatOrder.Contains(label) && StatRank(label) <= lastStat)
                    || (label is "Melee" or "Ranged" && !text[label.Length..].TrimStart().StartsWith("[one-action]", StringComparison.Ordinal)));
                var goesOn = label.Length == 0 || inner || afflictionPart || (current is "Melee" or "Ranged" && label is "Damage" or "Effect") || (current == "AC" && label is "Fort" or "Ref" or "Will") || (current == "Str" && ModifierKeys.Any(k => label.StartsWith(k, StringComparison.Ordinal))) || text.StartsWith("•", StringComparison.Ordinal)
                    || (current == "HP" && HitPointParts.Contains(label))
                    || (current != null && SpellHeading.IsMatch(current) && RankLabel.IsMatch(label))
                    || (current == "Rituals" && RankLabel.IsMatch(label))
                    || (current != null && !StatOrder.Contains(current) && current is not ("Melee" or "Ranged") && !SpellHeading.IsMatch(current) && current != "Rituals" && KnownLabels.Contains(label.ToLowerInvariant()));
                if (goesOn)
                {
                    if (lines.Count == 0)
                    {
                        throw new DegreesException($"Stat block on page {unit.Title.Page}: its first line has no label.");
                    }

                    JoinLine(lines[^1].Text, text, compounds);
                    lines[^1].Raw.Add((text, info, block));
                    continue;
                }

                if (!text.StartsWith(label, StringComparison.Ordinal))
                {
                    throw new DegreesException($"Stat block on page {unit.Title.Page}, column {block.Column}: a line's bold label is not at its start.");
                }

                var sb = new StringBuilder();
                JoinLine(sb, text[label.Length..].TrimStart(), compounds);
                lines.Add((label, sb, new List<(string, LineInfo, Block)> { (text, info, block) }));
            }
        }

        // The labelled lines must come in the book's order, each at most once; the four the pack test needs are required.
        var seen = new List<string>();
        foreach (var label in lines.Select(l => l.Label).Where(StatOrder.Contains))
        {
            if (seen.Contains(label) || (seen.Count > 0 && StatRank(label) < StatRank(seen[^1])))
            {
                throw new DegreesException($"Stat block on page {unit.Title.Page}: its labelled lines are not in the book's order (or one repeats).");
            }

            seen.Add(label);
        }

        foreach (var required in new[] { "Perception", "Str", "AC", "HP", "Speed" })
        {
            if (!seen.Contains(required))
            {
                throw new DegreesException($"Stat block on page {unit.Title.Page}: it has no {required} line.");
            }
        }

        var notes = new List<string>();
        var band = "interaction";
        var acSeen = false;
        var strikes = new StringBuilder();
        var abilities = new List<ClassFeature>();
        foreach (var (label, sb, raw) in lines)
        {
            // A book reference may wrap from one line to the next, so it is looked for again in the joined line.
            var value = Clean(DropBookRefs(sb.ToString())).TrimEnd(';', ' ');
            switch (label)
            {
                case "Perception":
                    ReadPerception(entry, unit, value);
                    break;
                case "Languages":
                    var langs = SplitTop(value, "; ");
                    parts.Languages.AddRange(SplitTop(langs[0], ", "));
                    parts.LanguageNotes += langs.Count - 1;
                    break;
                case "Skills":
                    entry.Raw.Add(new LabelledText("printedSkills", ReadSkills(unit, value)));
                    break;
                case "Str":
                    ReadModifiers(entry, unit, label + " " + value);
                    break;
                case "Items":
                    entry.Extracted.Add(new LabelledText("items", value));
                    break;
                case "AC":
                    ReadDefenses(entry, unit, value, notes);
                    acSeen = true;
                    break;
                case "HP":
                    ReadHitPoints(entry, unit, value, notes);
                    band = "defense";
                    break;
                case "Speed":
                    entry.Raw.Add(new LabelledText("speeds", ReadSpeeds(unit, value)));
                    band = "offense";
                    break;
                case "Melee" or "Ranged":
                    strikes.Append(ReadStrike(unit, label, value, parts.Riders));
                    break;
                case "Rituals":
                    parts.Spellcasting.Add(ReadSpellcasting(unit, "ritual", "ritual", value));
                    break;
                default:
                    if (SpellHeading.Match(label) is { Success: true } heading)
                    {
                        parts.Spellcasting.Add(ReadSpellcasting(unit, heading.Groups["tradition"].Value.ToLowerInvariant(), heading.Groups["kind"].Value.ToLowerInvariant(), value));
                        break;
                    }

                    if (band == "interaction" && acSeen)
                    {
                        throw new DegreesException($"Stat block on page {unit.Title.Page}: an ability sits between its AC and HP lines.");
                    }

                    abilities.Add(RenamedAbility(ReadAbility(unit, label, raw, band, compounds), range.Row.FeatureNames));
                    break;
            }
        }

        // A Strike rider names its creature's ability by the ability's book name: when a featureNames key said the ability in plain words, the rider says the plain name too.
        RenameRiders(strikes, abilities, parts.Riders);

        if (strikes.Length > 0)
        {
            entry.Raw.Add(new LabelledText("strikes", strikes.ToString()));
        }

        if (notes.Count > 0)
        {
            entry.Extracted.Add(new LabelledText("saveNote", string.Join("; ", notes)));
        }

        entry.Features.AddRange(abilities);

        // The creature's own paragraph (Q9): the rules-font text between its heading and its title line.
        if (unit.Description.Count > 0)
        {
            var text = new StringBuilder();
            foreach (var line in unit.Description.SelectMany(b => b.Lines))
            {
                JoinLine(text, SpanText.Normalize(line).Trim(), compounds);
            }

            if (Clean(DropBookRefs(text.ToString())) is { Length: > 0 } paragraph)
            {
                entry.Paragraphs.Add(paragraph);
                entry.Parts.Add(new LabelledText(string.Empty, paragraph));
            }
        }

        parts.BookRefs = bookRefsDropped - refsBefore;
        return entry;
    }

    private static void ReadPerception(ParsedEntry entry, StatBlockUnit unit, string value)
    {
        var m = Regex.Match(value, @"^(?<bonus>[+–-]\d+)(?: \((?<note>[^)]*)\))?(?:;\s*(?<senses>.*))?$", RegexOptions.CultureInvariant);
        if (!m.Success)
        {
            throw new DegreesException($"Stat block on page {unit.Title.Page}: its Perception line has a shape the parser does not know.");
        }

        entry.Raw.Add(new LabelledText("perceptionBonus", Signed(m.Groups["bonus"].Value, "Perception", unit).ToString(CultureInfo.InvariantCulture)));
        // A sense whose name a committed denylist holds (a sense the setting coined) is not shipped: it is taken out of the list and counted.
        var (kept, droppedSenses) = m.Groups["senses"].Success
            ? WithoutDeniedSenses(m.Groups["senses"].Value.Trim(), s => IsDeniedLoreSubject(s, w => DeniedWords.Value(Denylist.Hash(w)), (a, b) => DeniedPairs.Value(Denylist.PairHash(a, b))))
            : (string.Empty, 0);
        sensesDropped += droppedSenses;
        var senses = string.Join("; ", new[] { m.Groups["note"].Success ? "(" + m.Groups["note"].Value + ")" : null, kept.Length > 0 ? kept : null }.Where(s => !string.IsNullOrEmpty(s)));
        if (senses.Length > 0)
        {
            entry.Extracted.Add(new LabelledText("senses", senses));
        }
    }

    private static string ReadSkills(StatBlockUnit unit, string value)
    {
        var rows = new StringBuilder();
        foreach (var part in SplitTop(value, ", "))
        {
            var m = Regex.Match(part, @"^(?<name>[A-Za-z][A-Za-z'’ -]*?)(?: \((?<pre>[^)]*)\))? (?<bonus>[+–-]\d+)(?: \((?<note>[^)]*)\))?$", RegexOptions.CultureInvariant);
            if (!m.Success)
            {
                throw new DegreesException($"Stat block on page {unit.Title.Page}: a skill of a shape the parser does not know.");
            }

            var skillName = m.Groups["name"].Value.Trim();
            string key;
            var note = m.Groups["note"].Success ? m.Groups["note"].Value : null;
            if (skillName == "Lore")
            {
                key = "lore";
                note = string.Join("; ", new[] { m.Groups["pre"].Value, note }.Where(n => !string.IsNullOrEmpty(n)));
            }
            else if (skillName.EndsWith(" Lore", StringComparison.Ordinal) && char.IsLower(skillName[0]))
            {
                key = "lore"; // a Lore of the GM's choice ("any one Lore"): the words before it are its note
                note = string.Join("; ", new[] { skillName[..^5], note }.Where(n => !string.IsNullOrEmpty(n)));
            }
            else if (skillName.EndsWith(" Lore", StringComparison.Ordinal))
            {
                // A Lore whose subject a committed denylist holds (a plane's or a place's name) is not shipped: the row is dropped and counted.
                if (IsDeniedLoreSubject(skillName[..^5], w => DeniedWords.Value(Denylist.Hash(w)), (a, b) => DeniedPairs.Value(Denylist.PairHash(a, b))))
                {
                    (loreSkillsDropped ??= new List<string>()).Add(skillName[..^5]);
                    continue;
                }

                key = "lore:" + Slug(skillName[..^5]);
            }
            else if (SkillNames.Contains(skillName, StringComparer.Ordinal) && !m.Groups["pre"].Success)
            {
                key = skillName.ToLowerInvariant();
            }
            else if (skillName == "Craft" && !m.Groups["pre"].Success)
            {
                key = "crafting"; // a stat block that prints the skill's name short
            }
            else
            {
                throw new DegreesException($"Stat block on page {unit.Title.Page}: a skill that is none of the skills and no Lore.");
            }

            rows.Append("\n      - { skill: ").Append(YamlString(key)).Append(", bonus: ").Append(Signed(m.Groups["bonus"].Value, "skill bonus", unit).ToString(CultureInfo.InvariantCulture));
            if (!string.IsNullOrEmpty(note))
            {
                rows.Append(", note: ").Append(YamlString(note));
            }

            rows.Append(" }");
        }

        return rows.ToString();
    }

    private static void ReadModifiers(ParsedEntry entry, StatBlockUnit unit, string value)
    {
        var modifiers = SplitTop(value, ", ");
        if (modifiers.Count != ModifierKeys.Length)
        {
            throw new DegreesException($"Stat block on page {unit.Title.Page}: {modifiers.Count} attribute modifiers, not six.");
        }

        for (var i = 0; i < ModifierKeys.Length; i++)
        {
            var m = Regex.Match(modifiers[i], @"^(?<key>Str|Dex|Con|Int|Wis|Cha) (?<n>[+–-] ?\d+)$", RegexOptions.CultureInvariant);
            if (!m.Success || m.Groups["key"].Value != ModifierKeys[i])
            {
                throw new DegreesException($"Stat block on page {unit.Title.Page}: an attribute modifier that is not in the book's order and shape.");
            }

            entry.Raw.Add(new LabelledText(ModifierKeys[i].ToLowerInvariant(), Signed(m.Groups["n"].Value, "attribute modifier", unit).ToString(CultureInfo.InvariantCulture)));
        }
    }

    /// <summary>The AC line: AC (with a note after it in parentheses or a comma, and labelled notes before the saves), the three saves (each with an optional note in parentheses) and a note for all saves.</summary>
    private static void ReadDefenses(ParsedEntry entry, StatBlockUnit unit, string value, List<string> notes)
    {
        // A comma for the semicolon before the saves (a misprint in some stat blocks) is read as the semicolon.
        var parts = SplitTop(Regex.Replace(value, @"^(\d+), Fort ", "$1; Fort ", RegexOptions.CultureInvariant), "; ");
        var ac = Regex.Match(parts[0], @"^(?<ac>\d+)(?<note>.*)$", RegexOptions.CultureInvariant);
        var savesAt = parts.FindIndex(p => p.StartsWith("Fort ", StringComparison.Ordinal));
        if (!ac.Success || savesAt < 0)
        {
            throw new DegreesException($"Stat block on page {unit.Title.Page}: its AC line has a shape the parser does not know.");
        }

        entry.Raw.Add(new LabelledText("armorClass", ac.Groups["ac"].Value));
        var acNotes = new[] { ac.Groups["note"].Value.Trim().TrimStart(',').Trim() }.Concat(parts.Skip(1).Take(savesAt - 1)).Where(n => n.Length > 0).ToList();
        if (acNotes.Count > 0)
        {
            notes.Add("AC " + string.Join("; ", acNotes));
        }

        // A save with no comma before it (a misprint) is still the next save.
        var saves = SplitTop(Regex.Replace(parts[savesAt], @"(\d) (Ref|Will) ", "$1, $2 ", RegexOptions.CultureInvariant), ", ");
        var keys = new[] { ("Fort", "saveCon"), ("Ref", "saveDex"), ("Will", "saveWis") };
        if (saves.Count != 3)
        {
            throw new DegreesException($"Stat block on page {unit.Title.Page}: {saves.Count} saves, not three.");
        }

        for (var i = 0; i < 3; i++)
        {
            var m = Regex.Match(saves[i], @"^(?<save>Fort|Ref|Will) (?<n>[+–-] ?\d+)(?: \((?<note>[^)]*)\))?$", RegexOptions.CultureInvariant);
            if (!m.Success || m.Groups["save"].Value != keys[i].Item1)
            {
                throw new DegreesException($"Stat block on page {unit.Title.Page}: a save that is not in the book's order and shape.");
            }

            entry.Raw.Add(new LabelledText(keys[i].Item2, Signed(m.Groups["n"].Value, "save", unit).ToString(CultureInfo.InvariantCulture)));
            if (m.Groups["note"].Success)
            {
                notes.Add(m.Groups["save"].Value + " " + m.Groups["note"].Value);
            }
        }

        notes.AddRange(parts.Skip(savesAt + 1));
    }

    /// <summary>The HP line: the hit points, then parts set apart by semicolons. Immunities, weaknesses and resistances become rows; any other part (hardness, regeneration, a note) goes to the save note.</summary>
    private static void ReadHitPoints(ParsedEntry entry, StatBlockUnit unit, string value, List<string> notes)
    {
        var m = Regex.Match(value, @"^(?<hp>\d+)(?<rest>.*)$", RegexOptions.CultureInvariant);
        if (!m.Success)
        {
            throw new DegreesException($"Stat block on page {unit.Title.Page}: its HP line has no number.");
        }

        entry.Raw.Add(new LabelledText("hitPoints", m.Groups["hp"].Value));
        var other = new List<string>();
        foreach (var part in SplitTop(m.Groups["rest"].Value.Trim().TrimStart(',', ';').Trim(), "; "))
        {
            var word = part.Split(' ', 2)[0];
            if (!HitPointParts.Contains(word) || part.Length <= word.Length)
            {
                other.Add(part);
                continue;
            }

            var key = word.ToLowerInvariant();
            var rows = new StringBuilder();
            foreach (var item in SplitTop(part[(word.Length + 1)..], ", "))
            {
                var r = Regex.Match(item, @"^(?<type>.+?)(?: (?<v>\d+))?(?: \((?<ex>[^)]*)\))?$", RegexOptions.CultureInvariant);
                // A weakness may be named with no value (an ability that works as one).
                if (!r.Success)
                {
                    throw new DegreesException($"Stat block on page {unit.Title.Page}: a {key} item of a shape the parser does not know.");
                }

                rows.Append("\n      - { type: ").Append(YamlString(r.Groups["type"].Value.Trim()));
                if (r.Groups["v"].Success)
                {
                    rows.Append(", value: ").Append(r.Groups["v"].Value);
                }

                if (r.Groups["ex"].Success)
                {
                    rows.Append(", exception: ").Append(YamlString(r.Groups["ex"].Value));
                }

                rows.Append(" }");
            }

            entry.Raw.Add(new LabelledText(key, rows.ToString()));
        }

        if (other.Count > 0)
        {
            notes.Add("HP " + string.Join("; ", other));
        }
    }

    private static string ReadSpeeds(StatBlockUnit unit, string value)
    {
        var parts = SplitTop(value, "; ");
        var rows = new List<string>();
        var plain = new List<string>();
        foreach (var speed in SplitTop(parts[0], ", "))
        {
            var m = Regex.Match(speed, @"^(?:(?<type>burrow|climb|fly|swim) )?(?<v>\d+) feet(?: \((?<note>[^)]*)\))?$", RegexOptions.CultureInvariant);
            if (!m.Success && rows.Count > 0 && !speed.Any(char.IsDigit))
            {
                plain.Add(speed); // a way of moving with no number (a spell's effect the creature always has): a note
                continue;
            }

            if (!m.Success)
            {
                throw new DegreesException($"Stat block on page {unit.Title.Page}: a speed of a shape the parser does not know.");
            }

            var row = "{ type: " + (m.Groups["type"].Success ? m.Groups["type"].Value : "land") + ", value: " + m.Groups["v"].Value;
            rows.Add(row + (m.Groups["note"].Success ? ", note: " + YamlString(m.Groups["note"].Value) : string.Empty));
        }

        if (parts.Count > 1 || plain.Count > 0)
        {
            rows[^1] += ", note: " + YamlString(string.Join("; ", plain.Concat(parts.Skip(1))));
        }

        return string.Concat(rows.Select(r => "\n      - " + r + " }"));
    }

    private static string ReadStrike(StatBlockUnit unit, string label, string value, List<string> allRiders)
    {
        var raw = value.Replace("[1 action]", "[one-action]", StringComparison.Ordinal);
        var m = StrikeLine.Match(raw);
        if (!m.Success)
        {
            throw new DegreesException($"Stat block on page {unit.Title.Page}: a {label} Strike of a shape the parser does not know.");
        }

        var traitText = m.Groups["t1"].Success ? m.Groups["t1"].Value : m.Groups["t2"].Success ? m.Groups["t2"].Value : string.Empty;
        var traits = traitText.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(StatTraitKey);
        var damage = m.Groups["damage"].Value.Trim();
        var riders = new List<string>();
        if (m.Groups["effect"].Success)
        {
            riders.AddRange(SplitTop(m.Groups["effect"].Value.Replace(" and ", ", ", StringComparison.Ordinal), ", ")); // a Strike that deals no damage: its effect is its riders
        }

        var plus = damage.IndexOf(" plus ", StringComparison.Ordinal);
        if (plus >= 0)
        {
            riders.AddRange(SplitTop(damage[(plus + 6)..].Replace(" and ", ", ", StringComparison.Ordinal), ", "));
            damage = damage[..plus];
        }

        allRiders.AddRange(riders);
        return "\n      - { name: " + YamlString(m.Groups["name"].Value.Trim()) + ", bonus: " + Signed(m.Groups["bonus"].Value, "attack bonus", unit).ToString(CultureInfo.InvariantCulture)
            // A Strike that deals no damage has no damage key: the pack gates read no empty string.
            + ", range: " + label.ToLowerInvariant() + (damage.Length > 0 ? ", damage: " + YamlString(damage) : string.Empty) + ", traits: " + FlowStrings(traits) + ", riders: " + FlowStrings(riders) + " }";
    }

    /// <summary>
    /// A spellcasting line: the DC (and an attack bonus, or the focus points) before the first semicolon, then groups by rank (<c>4th a, b</c>), cantrips and constant spells with the rank they are cast at
    /// in parentheses (a bare <c>(4th)</c> goes on the group before it). A ritual line lists each ritual with its rank in parentheses. A spell may carry a count of uses (<c>×2</c>) and a note in parentheses.
    /// </summary>
    private static CreatureSpellcasting ReadSpellcasting(StatBlockUnit unit, string tradition, string kind, string value)
    {
        // A rank right after a note's closing parenthesis, with no semicolon before it (a misprint in some stat blocks), starts a group all the same.
        var parts = SplitTop(Regex.Replace(value, @"\) (?=(?:\d+(?:st|nd|rd|th)|Cantrips|Constant) )", "); ", RegexOptions.CultureInvariant), "; ");
        var head = Regex.Match(parts[0], @"^(?:(?<fp>\d+) Focus Points?, )?DC (?<dc>\d+)(?:, attack (?<atk>[+–-]\d+))?$", RegexOptions.CultureInvariant);
        if (!head.Success)
        {
            throw new DegreesException($"Stat block on page {unit.Title.Page}: a spellcasting line whose DC part has a shape the parser does not know.");
        }

        var ranks = new List<CreatureRank>();
        foreach (var part in parts.Skip(1))
        {
            // A constant group may give no rank: its rank is then 0, which the pack leaves out.
            var m = Regex.Match(part, @"^(?:(?<kind>Cantrips|Constant) )?\((?<rank>\d+)(?:st|nd|rd|th)\) (?<spells>.+)$|^(?<rank>\d+)(?:st|nd|rd|th),? (?<spells>.+)$|^(?<kind>Constant) (?<spells>[^(].+)$", RegexOptions.CultureInvariant);
            if (kind == "ritual")
            {
                foreach (var ritual in SplitTop(part, ", "))
                {
                    var r = Regex.Match(ritual, @"^(?<name>.+?) \((?<rank>\d+)(?:st|nd|rd|th)\)$", RegexOptions.CultureInvariant);
                    var rank = r.Success ? int.Parse(r.Groups["rank"].Value, CultureInfo.InvariantCulture) : 0;
                    var spell = new CreatureSpell(r.Success ? r.Groups["name"].Value : ritual, null, null);
                    if (ranks.FindIndex(x => x.Rank == rank) is var at && at >= 0)
                    {
                        ranks[at].Spells.Add(spell);
                    }
                    else
                    {
                        ranks.Add(new CreatureRank(rank, false, false, new List<CreatureSpell> { spell }));
                    }
                }

                continue;
            }

            if (!m.Success)
            {
                throw new DegreesException($"Stat block on page {unit.Title.Page}: a spell group of a shape the parser does not know.");
            }

            var groupKind = m.Groups["kind"].Value;
            var bare = part.StartsWith('(');
            var cantrips = groupKind == "Cantrips" || (bare && ranks.Count > 0 && ranks[^1].Cantrips);
            var constant = groupKind == "Constant" || (bare && ranks.Count > 0 && ranks[^1].Constant);
            if (bare && ranks.Count == 0)
            {
                throw new DegreesException($"Stat block on page {unit.Title.Page}: a spell group with a bare rank comes first.");
            }

            var spells = new List<CreatureSpell>();
            var list = m.Groups["spells"].Value;
            int? slots = null;
            if (Regex.Match(list, @"^\((?<n>\d+) slots?\) ", RegexOptions.CultureInvariant) is { Success: true } slotCount)
            {
                slots = int.Parse(slotCount.Groups["n"].Value, CultureInfo.InvariantCulture); // a spontaneous caster's spell slots of the rank
                list = list[slotCount.Length..];
            }

            foreach (var item in SplitTop(list, ", "))
            {
                var s = Regex.Match(item, @"^(?<name>[^()]+?)(?: \((?<note>[^)]*)\))?$", RegexOptions.CultureInvariant);
                if (!s.Success)
                {
                    throw new DegreesException($"Stat block on page {unit.Title.Page}: a spell of a shape the parser does not know.");
                }

                int? uses = null;
                var note = s.Groups["note"].Success ? s.Groups["note"].Value : null;
                // A count of uses (×2) may stand alone or among the note's other parts.
                if (note != null && SplitTop(note, ", ").FirstOrDefault(p => Regex.IsMatch(p, @"^×\d+$", RegexOptions.CultureInvariant)) is { } count)
                {
                    uses = int.Parse(count[1..], CultureInfo.InvariantCulture);
                    var others = SplitTop(note, ", ").Where(p => p != count).ToList();
                    note = others.Count > 0 ? string.Join(", ", others) : null;
                }

                spells.Add(new CreatureSpell(s.Groups["name"].Value.Trim(), uses, note));
            }

            ranks.Add(new CreatureRank(m.Groups["rank"].Success ? int.Parse(m.Groups["rank"].Value, CultureInfo.InvariantCulture) : 0, cantrips, constant, spells, slots));
        }

        return new CreatureSpellcasting(tradition, kind, int.Parse(head.Groups["dc"].Value, CultureInfo.InvariantCulture),
            head.Groups["atk"].Success ? Signed(head.Groups["atk"].Value, "spell attack", unit) : null, ranks, head.Groups["fp"].Success ? int.Parse(head.Groups["fp"].Value, CultureInfo.InvariantCulture) : null);
    }

    /// <summary>An ability: its bold name, then an optional action icon and trait list in either order, then its text (read as a glossary term's: a label of an ability's text opens a part).</summary>
    /// <summary>
    /// An ability whose name the row says in other words (<c>featureNames</c>, keyed by the hash of the book's name in lowercase, so the take-list never holds a coined word): it takes the plain
    /// name, and the book's own name is kept as <see cref="ClassFeature.BookName"/>, whose words are reserved names for the denylist as a class feature's are.
    /// </summary>
    internal static ClassFeature RenamedAbility(ClassFeature ability, IReadOnlyDictionary<string, string> featureNames)
    {
        if (featureNames.Count == 0 || MappedName(featureNames, ability.Name) is not { } plain)
        {
            return ability;
        }

        ability.BookName = ability.Name;
        ability.Name = plain;
        return ability;
    }

    private static ClassFeature ReadAbility(StatBlockUnit unit, string name, List<(string Line, LineInfo Info, Block Block)> raw, string band, HashSet<string> compounds)
    {
        var feature = new ClassFeature { Name = Clean(name), Band = band };
        var rest = raw[0].Line[name.Length..].TrimStart();
        for (var pass = 0; pass < 2; pass++)
        {
            if (feature.Actions == null && AbilityIcon.Match(rest) is { Success: true } icon)
            {
                var from = Icons[icon.Groups["icon"].Value].Actions;
                feature.Actions = icon.Groups["to"].Success ? Words(from) + "-" + Words(Icons[icon.Groups["to"].Value].Actions) : Words(from);
                rest = rest[icon.Length..];
            }

            if (feature.Traits.Count == 0 && AbilityTraits.Match(rest) is { Success: true } traits)
            {
                feature.Traits.AddRange(AbilityTraitKeys(traits.Groups["traits"].Value));
                rest = rest[traits.Length..];
            }
        }

        var holder = new ParsedEntry();
        var blocks = new List<Block>();
        var first = raw[0];
        var firstBlock = first.Block with { Lines = new List<string> { rest }, Info = new List<LineInfo> { first.Info with { Label = string.Empty } } };
        blocks.Add(firstBlock);
        foreach (var (line, info, block) in raw.Skip(1))
        {
            blocks.Add(block with { Lines = new List<string> { line }, Info = new List<LineInfo> { info } });
        }

        if (rest.Length > 0 || raw.Count > 1)
        {
            ReadTermText(holder, blocks, compounds);
        }

        // A book reference may wrap from one line to the next, so it is looked for again in the joined text.
        feature.Parts.AddRange(AbilityParts(holder.Parts.Select(p => p with { Text = DropBookRefs(p.Text) }).ToList(), feature.Traits));
        return feature;

        static string Words(string actions) => actions switch { "1" => "one", "2" => "two", "3" => "three", var other => other };
    }

    /// <summary>
    /// An ability's parts, repaired where the page's bold runs did not mark them: a trait list that wrapped to the text's first line is the ability's traits; a lead label ("Trigger",
    /// "Requirement") at the text's start opens a labelled part; and an affliction (a saving throw and stages) is cut into its labelled parts (Saving Throw, Onset, Maximum Duration,
    /// Stage N) from the part it starts in, also where a label wrapped from one line to the next. Each repair is counted.
    /// </summary>
    public static List<LabelledText> AbilityParts(List<LabelledText> parts, List<string> traits)
    {
        if (parts.Count == 0)
        {
            return parts;
        }

        if (traits.Count == 0 && parts[0].Label.Length == 0 && AbilityTraits.Match(parts[0].Text) is { Success: true } listed
            && (listed.Length == parts[0].Text.Length || char.IsUpper(parts[0].Text[listed.Length])))
        {
            traits.AddRange(AbilityTraitKeys(listed.Groups["traits"].Value));
            parts[0] = parts[0] with { Text = parts[0].Text[listed.Length..] };
            Repaired("ability trait list read from its text's first line");
            if (parts[0].Text.Length == 0)
            {
                parts.RemoveAt(0);
            }
        }

        if (parts.Count > 0 && parts[0].Label.Length == 0 && LeadLabel.Match(parts[0].Text) is { Success: true } lead)
        {
            parts[0] = new LabelledText(lead.Groups["label"].Value, parts[0].Text[lead.Length..]);
            Repaired("lead label of an ability's text marked");
        }

        // The affliction starts in the first part that is its saving throw or says it after a stop or a semicolon.
        var start = parts.FindIndex(p => p.Label == "Saving Throw" || AfflictionPart.Matches(p.Text).Any(m => m.Groups["label"].Value == "Saving Throw"));
        if (start < 0)
        {
            return parts;
        }

        var joined = string.Join(" ", parts.Skip(start).Select(p => p.Label.Length > 0 ? p.Label + " " + p.Text : p.Text));
        var labels = AfflictionPart.Matches(joined);
        if (!labels.Any(m => m.Groups["label"].Value == "Stage 1"))
        {
            return parts;
        }

        var result = parts.Take(start).ToList();
        if (joined[..labels[0].Index].Trim() is { Length: > 0 } before)
        {
            result.Add(new LabelledText(string.Empty, before));
        }

        for (var i = 0; i < labels.Count; i++)
        {
            var from = labels[i].Index + labels[i].Length;
            var to = i + 1 < labels.Count ? labels[i + 1].Index : joined.Length;
            result.Add(new LabelledText(labels[i].Groups["label"].Value, joined[from..to].Trim().TrimEnd(';').Trim()));
        }

        Repaired("affliction cut into its labelled parts");
        return result;
    }
}
