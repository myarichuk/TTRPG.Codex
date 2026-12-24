using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Codex.ContentImport.Pdf;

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
public sealed record StatBlockScan(List<StatBlockUnit> Units, List<Block> ReadPast, int Families, int Headings, int Sidebars, int ArtLabels, int Subheadings, int Others, int Orphans = 0,
    List<StatBlockTemplate>? Templates = null, int ListlessSections = 0, int TemplateHeadingsUsed = 0, List<string>? TemplateHashes = null);

/// <summary>
/// A section of a family's pages that tells the GM how to build a creature of the kind (a template) or lists abilities to pick from: a heading in the entry-header font with no title line under it, whose
/// text holds an ability list (body lines) besides its rules text and its sub-headings. It becomes one <c>rule</c> entry (Q6).
/// </summary>
public sealed class StatBlockTemplate
{
    public string Heading { get; set; } = string.Empty;
    public Block HeadingBlock { get; set; } = null!;

    /// <summary>The family heading the section stands under (null before the first one): only that family's creatures take the traits it grants.</summary>
    public string? Family { get; set; }

    /// <summary>Its rules text, its sub-headings (block-header) and its ability lists (body), in the page's order.</summary>
    public List<Block> Blocks { get; } = new();
}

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

    /// <summary>The subjects of the creature's named Lore skills, as printed: each a field a redaction row may name (<see cref="ParsedEntry.LoreField"/>).</summary>
    public List<string> LoreSubjects { get; } = new();

    /// <summary>What the resolution wrote for each spell's name (its id, or its quoted name when it links none), so a row's change to one spell's note finds that spell's own item.</summary>
    public Dictionary<string, string> SpellValues { get; } = new(StringComparer.Ordinal);

    /// <summary>The book references reading this stat block took out (see <see cref="EntriesStage.DropBookRefs"/>).</summary>
    public int BookRefs { get; set; }

    /// <summary>The number of book references the stat block's row pins (<see cref="TakeRow.BookRefs"/>).</summary>
    public int RowBookRefs { get; set; }

    /// <summary>The number of template-granted trait keys the stat block's row pins (<see cref="TakeRow.TemplateTraits"/>).</summary>
    public int RowTemplateTraits { get; set; }

    /// <summary>The trait keys a template of the row granted that the resolution took off this creature.</summary>
    public int TemplateTraits { get; set; }

    /// <summary>The spell groups with no rank reading this stat block joined to the group before (see <see cref="TakeRow.SpellGroupsJoined"/>).</summary>
    public int SpellGroupsJoined { get; set; }

    /// <summary>On a range's first stat block: the sections with no ability list its range read past (see <see cref="TakeRow.ListlessSections"/>).</summary>
    public int ListlessSections { get; set; }

    /// <summary>The row's pins of <see cref="SpellGroupsJoined"/> and <see cref="ListlessSections"/>.</summary>
    public int RowSpellGroupsJoined { get; set; }

    public int RowListlessSections { get; set; }

    /// <summary>On a range's first stat block: the headings of <see cref="TakeRow.TemplateHeadings"/> its range read as templates; the row's total must equal the list's length.</summary>
    public int TemplateHeadingsUsed { get; set; }

    /// <summary>On a range's first stat block: the hash of each of those headings (one per heading read as a template).</summary>
    public List<string> TemplateHashesUsed { get; set; } = new();

    public int RowTemplateHeadings { get; set; }

    /// <summary>The row's pin of the stat blocks with an unknown trait that a drop-entry row takes out (<see cref="TakeRow.UnknownTraitsDropped"/>).</summary>
    public int RowUnknownTraitsDropped { get; set; }

    /// <summary>The universal abilities the row lets a renamed ability link (<see cref="TakeRow.RenamedLinks"/>).</summary>
    public List<string> RowRenamedLinks { get; set; } = new();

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

    // A heading that sets "Innate" before the tradition (a misprint in some stat blocks) is read as meant.
    // A class's focus spells, headed by the class's word for them ("Cleric Domain Spells", "Druid Order Spells", or "Domain Spells" alone), are focus spells of the
    // class's tradition (FocusTraditions).
    private static readonly Regex SpellHeading = new(@"^(?:(?<tradition>Arcane|Divine|Occult|Primal) (?<kind>Innate|Prepared|Spontaneous|Focus)|(?<kind>Innate) (?<tradition>Arcane|Divine|Occult|Primal)|(?<focus>(?:Cleric )?Domain|Druid Order)) Spells$", RegexOptions.CultureInvariant);

    private static readonly Dictionary<string, string> FocusTraditions = new(StringComparer.Ordinal) { ["Cleric Domain"] = "divine", ["Domain"] = "divine", ["Druid Order"] = "primal" };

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
    // A stage may also follow a comma (a misprint for the semicolon).
    private static readonly Regex AfflictionPart = new(@"(?:^|(?<=[;.])\s+|(?<=,)\s+(?=Stage \d))(?<label>Saving Throw|Onset|Maximum Duration|Stage \d+)\.?\s+", RegexOptions.CultureInvariant);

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
    public static List<string> AbilityTraitKeys(string inner) => AbilityTraitKeys(inner, out _);

    /// <summary>
    /// The trait keys of an ability's parenthetical, less its page pointers; a part that points the reader at another ability (<c>and see ...</c>, <c>see ...</c>) is no trait either: it comes
    /// back in <paramref name="seeAlso"/> (as "(see ...)", the "and" that joined it to a page pointer gone) for the ability's text to keep.
    /// </summary>
    public static List<string> AbilityTraitKeys(string inner, out string? seeAlso)
    {
        var parts = inner.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var pages = parts.Count(p => PagePointer.IsMatch(p));
        pagePointersDropped += pages;
        var see = parts.Where(p => SeeAlsoPart.IsMatch(p)).Select(p => SeeAlsoPart.Replace(p, "see ")).ToList();
        seeAlso = see.Count > 0 ? "(" + string.Join(", ", see) + ")" : null;
        return parts.Where(p => !PagePointer.IsMatch(p) && !SeeAlsoPart.IsMatch(p)).Select(StatTraitKey).ToList();
    }

    /// <summary>A part of an ability's parenthetical that sends the reader to another ability: no trait.</summary>
    private static readonly Regex SeeAlsoPart = new(@"^(?:and )?see (?=\S)", RegexOptions.CultureInvariant);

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

    // A Strike label with its weapon's name before the action icon, as GlyphHeader reads it ("Melee jaws"), and a Strike line's text after its label that opens with
    // the icon or with a lowercase weapon name and then the icon.
    private static readonly Regex StrikeLabelFirst = new(@"^(?:Melee|Ranged) [a-z]", RegexOptions.CultureInvariant);
    private static readonly Regex StrikeIconFirst = new(@"^(?:[a-z][a-z'’ -]* )?\[one-action\]", RegexOptions.CultureInvariant);
    // A Strike's line after its label (Melee, Ranged): the action icon, then the weapon's name; a few lines set the name before the icon ("jaws [one-action] +27").
    private static readonly Regex StrikeLine = new(@"^(?:\[one-action\] )?(?<name>[^(+–\-\d][^(]*?)(?: \[one-action\])?(?: \((?<t1>[^)]*)\))? (?<bonus>[+–-] ?\d+)(?: \((?<t2>[^)]*)\))?[,;]? (?:Damage (?<damage>.+)|Effect (?<effect>.+))$", RegexOptions.CultureInvariant);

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
    public static StatBlockScan ScanStatBlocks(IReadOnlyList<Block> slice, IReadOnlyCollection<string>? templateHeadings = null)
    {
        var units = new List<StatBlockUnit>();
        var templates = new List<StatBlockTemplate>();
        var readPast = new List<Block>();
        var sidebarColumns = new HashSet<(int Page, int Column)>();
        int families = 0, headings = 0, sidebars = 0, art = 0, subheadings = 0, others = 0, orphans = 0, listless = 0;
        // The hash of each listed heading read as a template (a hash may name only one heading: see CheckCreatureRowPins).
        var listedHashes = new List<string>();
        // A heading the row lists by hash (TakeRow.TemplateHeadings) is a template even when an ability list or a table opens its text, before any sub-heading.
        bool Listed(string? h) => h != null && templateHeadings != null && templateHeadings.Contains(Denylist.Hash(h.ToLowerInvariant()), StringComparer.OrdinalIgnoreCase);
        var inOther = false;
        string? family = null;
        string? heading = null;
        Block? headingBlock = null;
        List<Block>? description = null;
        StatBlockUnit? open = null;
        // The blocks in the wide column after the last creature heading (its paragraph, sub-headings, lore), so a heading that turns out to be a template takes them back.
        var sinceHeading = new List<Block>();
        StatBlockTemplate? template = null;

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
                template = null;
            }

            // An open template takes its text, sub-headings and ability lists in the wide column, up to the next heading, title line or other stat block.
            if (template != null && b.Role is "rules" or "body" or "block-header" && !IsSidebarColumn(b) && !(b.Role == "block-header" && (OtherTitle.IsMatch(SpanText.Normalize(string.Join(' ', b.Lines)).Trim()))))
            {
                template.Blocks.Add(b);
                continue;
            }

            // A sidebar's title in the narrow column does not end the template: its text goes on in the wide column after it.
            if (!(b.Role == "block-header" && IsSidebarColumn(b)))
            {
                template = null;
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
                    sinceHeading = new List<Block>();
                    open = null;
                    continue;
                case "block-header" when StatTitleOf(b) is { } title:
                    if (headingBlock != null && IsLoreHeading(heading, family, title.Name))
                    {
                        // A family whose one creature is named as the family needs no creature heading: a heading over its title line that says no word of that name is a section of the
                        // family's lore, read past with its text (it names no creature, so no word of it is the creature's coined name).
                        subheadings++;
                        readPast.Add(headingBlock);
                        readPast.AddRange(description ?? new List<Block>());
                        heading = null;
                        headingBlock = null;
                        description = null;
                    }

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
                    // stat block, so a body block after it fails as outside one, unless the creature heading above it is a template's (see below).
                    subheadings++;
                    readPast.Add(b);
                    readPast.AddRange(description ?? new List<Block>());
                    if (headingBlock != null)
                    {
                        sinceHeading.AddRange(description ?? new List<Block>());
                        sinceHeading.Add(b);
                    }

                    description = null;
                    open = null;
                    continue;
                case "tag" when open != null && open.Body.Count == 0:
                    open.Tags.Add(b);
                    continue;
                case "body" when open != null:
                    open.Body.Add(b);
                    continue;
                case "body" when headingBlock != null && heading != null && !sinceHeading.Any(x => x.Role == "block-header") && !Listed(heading):
                    // A heading with no title line and no sub-heading of an ability list before its first body block: an item's curse or a religion's benefits, not a template (Q6). No item or
                    // hazard type fits such a section, so it and the text under it are read past with the text since the heading, and counted.
                    listless++;
                    readPast.Add(headingBlock);
                    readPast.AddRange(description ?? new List<Block>());
                    readPast.Add(b);
                    heading = null;
                    headingBlock = null;
                    description = null;
                    inOther = true;
                    continue;
                case "body" when headingBlock != null && heading != null:
                    // An ability list under a heading that no title line has followed, after the sub-heading of the list: the heading is a template's (or an ability list's). It takes back the
                    // text read past since the heading, and the blocks after it, up to the next heading or title line (Q6: a rule entry).
                    if (!sinceHeading.Any(x => x.Role == "block-header"))
                    {
                        listedHashes.Add(Denylist.Hash(heading.ToLowerInvariant()));
                    }

                    template = new StatBlockTemplate { Heading = heading, HeadingBlock = headingBlock, Family = family };
                    template.Blocks.AddRange(sinceHeading.Concat(description ?? new List<Block>()));
                    readPast.RemoveAll(template.Blocks.Contains);
                    template.Blocks.Add(b);
                    templates.Add(template);
                    heading = null;
                    headingBlock = null;
                    description = null;
                    continue;
                case "rules" when description != null:
                    description.Add(b);
                    continue;
                case "rules":
                    readPast.Add(b); // the family's lore
                    if (headingBlock != null)
                    {
                        sinceHeading.Add(b);
                    }

                    continue;
                default:
                    throw new DegreesException($"Stat blocks: a {b.Role} block on page {b.Page}, column {b.Column} is outside any stat block, heading or sidebar, a shape the parser does not know.");
            }
        }

        EndOrphan();
        return new StatBlockScan(units, readPast, families, headings, sidebars, art, subheadings, others, orphans, templates, listless, listedHashes.Count, listedHashes);
    }

    /// <summary>
    /// Whether the heading over a title line is a section of the family's lore rather than the creature's own heading: the title names the creature as the family does, and the heading says no
    /// word of that name.
    /// </summary>
    public static bool IsLoreHeading(string? heading, string? family, string titleName)
    {
        if (heading == null || family == null || !string.Equals(family.Trim(), titleName.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var nameWords = PackWordCheck.Words(titleName).Select(w => w.ToLowerInvariant()).ToHashSet(StringComparer.Ordinal);
        return !PackWordCheck.Words(heading).Any(w => nameWords.Contains(w.ToLowerInvariant()));
    }

    /// <summary>The narrow sidebar column of the monster book's pages: the left one on an odd page, the right one on an even page (the row pins the gutter between them, see <see cref="TakeRow.PageGutters"/>).</summary>
    private static bool IsSidebarColumn(Block b) => b.Column == TakeRow.PageSide(b.Page);

    /// <summary>The blocks a <c>statblocks</c> range reads past (family lore, sidebars, picture labels): left-out text for the denylist.</summary>
    public static List<Block> StatBlockFlavor(List<Block> slice, TakeRow row) => ScanStatBlocks(slice, row.TemplateHeadings).ReadPast;

    /// <summary>The <c>statblocks</c> parser: one <c>creature</c> entry per stat block (see <see cref="ScanStatBlocks"/> and <see cref="ReadStatBlock"/>).</summary>
    private static List<ParsedEntry> ParseStatBlocks(TakenRange range, List<Block> slice, string book, HashSet<string> compounds)
    {
        var scan = ScanStatBlocks(slice, range.Row.TemplateHeadings);
        var creatures = scan.Units.Select(u => ReadStatBlock(range, book, u, compounds)).ToList();
        // The range's sections read past with no ability list are counted on its first stat block, so the row's total can be checked with its other pins (see ImportPipeline.ResolveCreatures).
        if (creatures.FirstOrDefault()?.Creature is { } first)
        {
            first.ListlessSections = scan.ListlessSections;
            first.TemplateHeadingsUsed = scan.TemplateHeadingsUsed;
            first.TemplateHashesUsed = scan.TemplateHashes ?? new List<string>();
        }
        else if (scan.TemplateHeadingsUsed > 0)
        {
            throw new DegreesException($"Stat blocks ({range.Row.Chapter}): a range with no stat block reads {scan.TemplateHeadingsUsed} heading(s) of the row's templateHeadings as templates; a range needs a stat block to count them on.");
        }
        else if (scan.ListlessSections > 0)
        {
            throw new DegreesException($"Stat blocks ({range.Row.Chapter}): a range with no stat block has {scan.ListlessSections} heading(s) with text but no ability list.");
        }

        return creatures.Concat((scan.Templates ?? new List<StatBlockTemplate>()).Select(t => ReadTemplate(range, book, t, compounds))).ToList();
    }

    /// <summary>
    /// A template or ability-list section (Q6) as one <c>rule</c> entry of the row's category, named by its heading: its rules text, its sub-headings as paragraphs in title case and its ability lists
    /// (each ability's bold name a label), read as a rules section's body is. Book references are taken out (counted with the run's, not with the row's stat blocks).
    /// </summary>
    private static ParsedEntry ReadTemplate(TakenRange range, string book, StatBlockTemplate template, HashSet<string> compounds)
    {
        // The heading in title case, small words in lowercase, as the other headings' names are (the book sets one with a capital article).
        var rule = NewEntry(range, book, TitleCase(template.Heading), compounds, "rule", "rules", range.Row.Category);
        rule.Template = true;
        rule.TemplateFamily = template.Family;
        var parts = new List<(string Label, StringBuilder Text)>();
        var open = false; // whether the last part takes the next line
        foreach (var block in template.Blocks)
        {
            if (block.Role == "block-header")
            {
                parts.Add((string.Empty, new StringBuilder(TitleCase(Clean(string.Join(' ', block.Lines))))));
                open = false;
                continue;
            }

            for (var i = 0; i < block.Lines.Count; i++)
            {
                var text = SpanText.Normalize(block.Lines[i]).Trim();
                var label = SpanText.Normalize(block.Info?[i].Label ?? string.Empty).Trim().TrimEnd(';', ',', '.').Trim();
                // An affliction's label at a line's start (a stage) goes on the open ability's text, as in a stat block.
                if (block.Role == "body" && label.Length > 0 && text.StartsWith(label, StringComparison.Ordinal) && !(open && AfflictionLabel.IsMatch(label)))
                {
                    // An ability of the list: its bold name opens a labelled part, as a stat block's ability does; its icon and traits stay in its text.
                    parts.Add((label, new StringBuilder(text[label.Length..].TrimStart())));
                    open = true;
                }
                else if (!open || text.StartsWith('•') || (block.Role == "rules" && i == 0))
                {
                    parts.Add((string.Empty, new StringBuilder(text)));
                    open = true;
                }
                else
                {
                    JoinLine(parts[^1].Text, text, compounds);
                }
            }
        }

        rule.Parts = parts.Select(p => new LabelledText(p.Label, Clean(DropBookRefs(p.Text.ToString()))))
            .Where(p => p.Label.Length > 0 || p.Text.Length > 0).ToList();
        rule.Paragraphs = rule.Parts.Where(p => p.Label.Length == 0).Select(p => p.Text).ToList();
        return rule;
    }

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
        var parts = new CreatureParts
        {
            RowBookRefs = range.Row.BookRefs, RowTemplateTraits = range.Row.TemplateTraits, RowSpellGroupsJoined = range.Row.SpellGroupsJoined, RowListlessSections = range.Row.ListlessSections, RowTemplateHeadings = range.Row.TemplateHeadings.Count, RowUnknownTraitsDropped = range.Row.UnknownTraitsDropped,
            RowRenamedLinks = range.Row.RenamedLinks, Level = unit.Level,
        };
        var joinedBefore = spellGroupsJoined;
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

                // So is a cell of capitals alone that ends a stat line, set apart from the line's words by a gap: a word of a picture's label on the same baseline.
                if (info.Cells is { Count: >= 2 } cells && PictureLabelLine.IsMatch(cells[^1].Text.Trim()) && text.EndsWith(" " + cells[^1].Text.Trim(), StringComparison.Ordinal))
                {
                    text = text[..^(cells[^1].Text.Trim().Length + 1)].TrimEnd();
                    Repaired("picture label word taken off a stat line's end");
                }

                var label = SpanText.Normalize(info.Label).Trim().TrimEnd(';', ',').Trim();
                // A bold run may take in what follows a label with no space before it (a minus sign): the label is the word.
                if (StatOrder.Concat(new[] { "Melee", "Ranged", "Rituals" }).FirstOrDefault(k => label.Length > k.Length && label.StartsWith(k, StringComparison.Ordinal) && !char.IsLetter(label[k.Length])) is { } known)
                {
                    label = known;
                }

                // An ability whose action icon the page set as text: the words before the icon are its name, whatever the line's bold label says. A Strike line that sets
                // its weapon's name before the icon ("Melee jaws [one-action] +27") is a Strike, no ability (see StrikeLine).
                if (GlyphHeader.Match(text) is { Success: true } glyph && glyph.Groups["name"].Value is var glyphName
                    && !StatOrder.Contains(glyphName) && glyphName is not ("Melee" or "Ranged" or "Rituals") && !StrikeLabelFirst.IsMatch(glyphName) && !KnownLabels.Contains(glyphName.ToLowerInvariant()) && !SpellHeading.IsMatch(glyphName))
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
                    || (label is "Melee" or "Ranged" && !StrikeIconFirst.IsMatch(text[label.Length..].TrimStart())));
                var goesOn = label.Length == 0 || inner || afflictionPart || (current is "Melee" or "Ranged" && label is "Damage" or "Effect") || (current == "AC" && label is "Fort" or "Ref" or "Will") || (current == "Str" && ModifierKeys.Any(k => label.StartsWith(k, StringComparison.Ordinal))) || text.StartsWith("•", StringComparison.Ordinal)
                    || (current == "HP" && HitPointParts.Contains(label))
                    // The HP line of a creature's next part ("HP (head) 15") goes on the first part's line (see ReadHitPoints).
                    || (current == "HP" && label == "HP" && text.StartsWith("HP (", StringComparison.Ordinal) && lines[^1].Raw[0].Line.StartsWith("HP (", StringComparison.Ordinal))
                    || (current != null && SpellHeading.IsMatch(current) && RankLabel.IsMatch(label))
                    || (current == "Rituals" && RankLabel.IsMatch(label))
                    || (current != null && !StatOrder.Contains(current) && current is not ("Melee" or "Ranged") && !SpellHeading.IsMatch(current) && current != "Rituals" && KnownLabels.Contains(label.ToLowerInvariant()));
                // A bold number at a line's start inside an ability is an item of a numbered list in its text (a roll's results, "5 poison damage"), no ability's name: the line goes on the
                // ability's text with no label, after the list's separator (a semicolon) where the line before ends with none.
                if (!goesOn && inAbility && NumberedItem.IsMatch(label) && text.StartsWith(label + " ", StringComparison.Ordinal))
                {
                    var (prevLine, prevInfo, prevBlock) = lines[^1].Raw[^1];
                    // A stage's number that the line break parted from its "Stage" label is that label's, no list item: no separator goes between them.
                    if (!Regex.IsMatch(prevLine.TrimEnd(), @"(?:[;:.,]|\bStage)$", RegexOptions.CultureInvariant))
                    {
                        lines[^1].Raw[^1] = (prevLine.TrimEnd() + ";", prevInfo, prevBlock);
                        lines[^1].Text.Append(';');
                    }

                    info = info with { Label = string.Empty };
                    goesOn = true;
                    Repaired("numbered list item kept in its ability's text");
                }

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
                    entry.Raw.Add(new LabelledText("printedSkills", ReadSkills(unit, value, parts.LoreSubjects)));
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
                        parts.Spellcasting.Add(heading.Groups["focus"].Success
                            ? ReadSpellcasting(unit, FocusTraditions[heading.Groups["focus"].Value], "focus", value)
                            : ReadSpellcasting(unit, heading.Groups["tradition"].Value.ToLowerInvariant(), heading.Groups["kind"].Value.ToLowerInvariant(), value));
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
            // A Strike named for a coined weapon is said by the row's featureNames key for that name (the plain weapon the book says it works as), in lowercase as Strikes are.
            var named = Regex.Replace(strikes.ToString(), @"(?<=\{ name: "")(?<name>[^""]+)(?="")",
                m => MappedName(range.Row.FeatureNames, m.Groups["name"].Value) is { } plain ? plain.ToLowerInvariant() : m.Value, RegexOptions.CultureInvariant);
            strikes.Clear().Append(named);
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
                // A picture's label set among the paragraph's lines is no part of it, as in the stat lines.
                if (PictureLabelLine.IsMatch(SpanText.Normalize(line).Trim()))
                {
                    parts.PictureLabels++;
                    continue;
                }

                JoinLine(text, SpanText.Normalize(line).Trim(), compounds);
            }

            if (Clean(DropBookRefs(WithoutPictureLabelWords(text.ToString(), () => parts.PictureLabels++))) is { Length: > 0 } paragraph)
            {
                entry.Paragraphs.Add(paragraph);
                entry.Parts.Add(new LabelledText(string.Empty, paragraph));
            }
        }

        parts.BookRefs = bookRefsDropped - refsBefore;
        parts.SpellGroupsJoined = spellGroupsJoined - joinedBefore;
        return entry;
    }

    private static void ReadPerception(ParsedEntry entry, StatBlockUnit unit, string value)
    {
        // A comma for the semicolon before the senses (a misprint in some stat blocks) is read as the semicolon, only before a sense's lowercase name: anything else after a comma is no
        // sense list and fails. A note in parentheses after the bonus is the Perception's note, not a sense: it is kept as text, first, before the senses.
        var m = Regex.Match(value, @"^(?<bonus>[+–-]\d+)(?: \((?<note>[^)]*)\))?(?:(?:;\s*|,\s*(?=[a-z]))(?<senses>.*))?$", RegexOptions.CultureInvariant);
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

    /// <summary>
    /// A missing comma after a skill's bonus, before the next skill's name and bonus (a misprint), parts the two skills all the same. A space inside a skill's parenthesized note
    /// (a bonus for one use of the skill) is never such a misprint.
    /// </summary>
    public static string SkillCommas(string value) =>
        Regex.Replace(value, @"(?<=[+–-]\d+) (?=[A-Z][A-Za-z'’ -]*? [+–-]\d)", m =>
        {
            var before = value[..m.Index];
            if (before.Count(c => c == '(') > before.Count(c => c == ')'))
            {
                return m.Value;
            }

            Repaired("missing comma between two skills");
            return ", ";
        }, RegexOptions.CultureInvariant);

    private static string ReadSkills(StatBlockUnit unit, string value, List<string> loreSubjects)
    {
        var rows = new StringBuilder();
        value = SkillCommas(value);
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
                loreSubjects.Add(skillName[..^5]); // a redaction row may name it (ParsedEntry.LoreField)
            }
            else if (SkillNames.Contains(skillName, StringComparer.Ordinal) && !m.Groups["pre"].Success)
            {
                key = skillName.ToLowerInvariant();
            }
            else if (ShortSkillNames.TryGetValue(skillName, out var shortKey) && !m.Groups["pre"].Success)
            {
                key = shortKey; // a stat block that prints the skill's name short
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
        // A missing comma before a modifier (a misprint in some stat blocks) is read as the comma.
        var modifiers = SplitTop(Regex.Replace(value, @"(\d) (?=(?:Dex|Con|Int|Wis|Cha) [+–-])", "$1, ", RegexOptions.CultureInvariant), ", ");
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
        // So is a comma for the semicolon after the Will save, before the note for all saves.
        var parts = SplitTop(Regex.Replace(Regex.Replace(value, @"^(\d+), Fort ", "$1; Fort ", RegexOptions.CultureInvariant),
            @"(Will [+–-] ?\d+(?: \([^)]*\))?), ", "$1; ", RegexOptions.CultureInvariant), "; ");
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
        // A creature of several parts prints an HP line for each, the part in parentheses first ("(body) 90"; the next part's line joined after it): the first part's number is its hit points,
        // and the part's name and the other parts' lines are notes.
        var m = Regex.Match(value, @"^(?:\((?<part>[^)]+)\) )?(?<hp>\d+)(?<rest>.*)$", RegexOptions.CultureInvariant);
        if (!m.Success)
        {
            throw new DegreesException($"Stat block on page {unit.Title.Page}: its HP line has no number.");
        }

        entry.Raw.Add(new LabelledText("hitPoints", m.Groups["hp"].Value));
        var other = new List<string>();
        var rest = m.Groups["rest"].Value;
        if (m.Groups["part"].Success)
        {
            other.Add("(" + m.Groups["part"].Value + ")");
            rest = Regex.Replace(rest, @" HP (?=\()", "; HP ", RegexOptions.CultureInvariant);
        }

        // A comma for the semicolon before a defense label (a misprint: "Weaknesses holy 10, Immunities fear") is read as the semicolon.
        var labelAfterComma = new Regex(@", (?=(?:Immunities|Resistances|Weaknesses) )", RegexOptions.CultureInvariant);
        if (labelAfterComma.IsMatch(rest))
        {
            rest = labelAfterComma.Replace(rest, "; ");
            Repaired("comma for the semicolon before a defense label");
        }

        foreach (var part in SplitTop(rest.Trim().TrimStart(',', ';').Trim(), "; "))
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

                var type = r.Groups["type"].Value.Trim();
                var amount = r.Groups["v"].Success ? r.Groups["v"].Value : null;
                // A resistance printed as a bare number with an exception that names a material (a misprint that left out its damage type) is the physical resistance that material
                // overcomes. Any other item with no type (a number alone) fails.
                if (Regex.IsMatch(type, @"^\d+$", RegexOptions.CultureInvariant))
                {
                    if (key != "resistances" || amount != null || !r.Groups["ex"].Success || !PhysicalMaterialException.IsMatch(r.Groups["ex"].Value))
                    {
                        throw new DegreesException($"Stat block on page {unit.Title.Page}: a {key} item with a number and no type.");
                    }

                    (type, amount) = ("physical", type);
                    Repaired("resistance with no damage type read as physical");
                }

                rows.Append("\n      - { type: ").Append(YamlString(type));
                if (amount != null)
                {
                    rows.Append(", value: ").Append(amount);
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
        // A semicolon for the comma before the other speeds (a misprint: "35 feet; burrow 25 feet, climb 25 feet") parts them from the land speed all the same: a part after
        // the first gives its named speeds with a number to the speeds, and only the rest of it stays a note ("20 feet; burrow 20 feet, earth glide").
        var speedItem = new Regex(@"^(?<type>burrow|climb|fly|swim) \d+ feet(?: \([^)]*\))?$", RegexOptions.CultureInvariant);
        for (var i = parts.Count - 1; i > 0; i--)
        {
            var items = SplitTop(parts[i], ", ").ToLookup(p => speedItem.IsMatch(p));
            if (items[true].Any())
            {
                parts[0] += ", " + string.Join(", ", items[true]);
                if (items[false].Any()) parts[i] = string.Join(", ", items[false]);
                else parts.RemoveAt(i);
                Repaired("semicolon for the comma before the other speeds");
            }
        }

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
            // A stray comma before "plus" (a misprint) is no part of the damage.
            damage = damage[..plus].TrimEnd(',');
        }
        // "and" for "plus" before a rider with no dice (a misprint: "2d10+13 bludgeoning and binding stone") parts the rider off all the same; "and" before more dice
        // ("2d6+8 piercing and 1d6 fire") is the damage's own.
        else if (Regex.Match(damage, @"^(?<damage>.*\d.*?) and (?<rider>[a-z][^\d]*)$", RegexOptions.CultureInvariant) is { Success: true } andRider)
        {
            riders.Add(andRider.Groups["rider"].Value);
            damage = andRider.Groups["damage"].Value;
            Repaired("\"and\" for \"plus\" before a Strike's rider");
        }

        allRiders.AddRange(riders);
        // A Melee Strike with a range trait (a misprint for Ranged: "Melee fire ray (range 100 feet)") is a ranged Strike.
        var range = label.ToLowerInvariant();
        if (range == "melee" && Regex.IsMatch(traitText, @"(?:^|, )range (?:increment )?\d+ feet\b", RegexOptions.CultureInvariant))
        {
            range = "ranged";
            Repaired("Melee label on a Strike with a range trait read as Ranged");
        }

        return "\n      - { name: " + YamlString(m.Groups["name"].Value.Trim()) + ", bonus: " + Signed(m.Groups["bonus"].Value, "attack bonus", unit).ToString(CultureInfo.InvariantCulture)
            // A Strike that deals no damage has no damage key: the pack gates read no empty string.
            + ", range: " + range + (damage.Length > 0 ? ", damage: " + YamlString(damage) : string.Empty) + ", traits: " + FlowStrings(traits) + ", riders: " + FlowStrings(riders) + " }";
    }

    /// <summary>
    /// A spellcasting line: the DC (and an attack bonus, or the focus points) before the first semicolon, then groups by rank (<c>4th a, b</c>), cantrips and constant spells with the rank they are cast at
    /// in parentheses (a bare <c>(4th)</c> goes on the group before it). A ritual line lists each ritual with its rank in parentheses. A spell may carry a count of uses (<c>×2</c>) and a note in parentheses.
    /// </summary>
    private static CreatureSpellcasting ReadSpellcasting(StatBlockUnit unit, string tradition, string kind, string value)
    {
        // A rank right after a note's closing parenthesis, with no semicolon before it (a misprint in some stat blocks), starts a group all the same.
        // A comma before a cantrip or constant group (another misprint) is read as the semicolon.
        // A rank group right after the DC part with no semicolon (a misprint) starts a group all the same.
        if (Regex.Match(value, @"^(?:\(?\d+ Focus Points?\)?, )?DC \d+(?:, attack [+–-]\d+)? (?=(?:\d+(?:st|nd|rd|th)|Cantrips|Constant) )", RegexOptions.CultureInvariant) is { Success: true } noSemicolon)
        {
            value = value[..(noSemicolon.Length - 1)] + "; " + value[noSemicolon.Length..];
            Repaired("missing semicolon after a spellcasting DC");
        }

        var parts = SplitTop(CommaBeforeGroupAsSemicolon(Regex.Replace(value, @"\) (?=(?:\d+(?:st|nd|rd|th)|Cantrips|Constant) )", "); ", RegexOptions.CultureInvariant)), "; ");
        // A focus pool the book sets in parentheses ("(2 Focus Points), DC 29") is read as the plain one.
        var head = Regex.Match(parts[0], @"^(?:(?<open>\()?(?<fp>\d+) Focus Points?(?(open)\)), )?DC (?<dc>\d+)(?:, attack (?<atk>[+–-]\d+))?$", RegexOptions.CultureInvariant);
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
                // A ritual group may give its rank first, as a spell group does ("5th a, b"): each ritual of it takes that rank.
                var group = Regex.Match(part, @"^(?<rank>\d+)(?:st|nd|rd|th) (?<list>[^(].*)$", RegexOptions.CultureInvariant);
                foreach (var ritual in SplitTop(group.Success ? group.Groups["list"].Value : part, ", "))
                {
                    var r = group.Success ? group : Regex.Match(ritual, @"^(?<name>.+?) \((?<rank>\d+)(?:st|nd|rd|th)\)$", RegexOptions.CultureInvariant);
                    var rank = r.Success ? int.Parse(r.Groups["rank"].Value, CultureInfo.InvariantCulture) : 0;
                    var spell = new CreatureSpell(group.Success ? ritual.Trim() : r.Success ? r.Groups["name"].Value : ritual, null, null);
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

            // A group with no rank after another group (a semicolon for a comma, a misprint) goes on the group before it, only in the shape seen: a plain list of lowercase spell names, each with
            // an optional note. Each one is counted and the row pins the count (TakeRow.SpellGroupsJoined); any other shape fails below.
            if (!m.Success && ranks.Count > 0 && NoRankGroup.IsMatch(part))
            {
                ranks[^1].Spells.AddRange(SpellItems(part));
                Repaired("spell group with no rank read as the group before it");
                spellGroupsJoined++;
                continue;
            }

            // The same shape as the first group (the book prints no rank for it): a group of its own with no rank (0, which the pack leaves out), counted in the same pin.
            if (!m.Success && ranks.Count == 0 && NoRankGroup.IsMatch(part))
            {
                ranks.Add(new CreatureRank(0, false, false, SpellItems(part)));
                Repaired("spell group with no rank read as a group with no rank");
                spellGroupsJoined++;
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

            var list = m.Groups["spells"].Value;
            int? slots = null;
            if (Regex.Match(list, @"^\((?<n>\d+) slots?\) ", RegexOptions.CultureInvariant) is { Success: true } slotCount)
            {
                slots = int.Parse(slotCount.Groups["n"].Value, CultureInfo.InvariantCulture); // a spontaneous caster's spell slots of the rank
                list = list[slotCount.Length..];
            }

            var spells = SpellItems(list);
            ranks.Add(new CreatureRank(m.Groups["rank"].Success ? int.Parse(m.Groups["rank"].Value, CultureInfo.InvariantCulture) : 0, cantrips, constant, spells, slots));
        }

        IEnumerable<string> MissingCommaAfterNote(string item)
        {
            if (Regex.Match(item, @"^(?<a>[a-z][^()]*? \([^()]*\)) (?<b>[a-z][^()]*?(?: \([^()]*\))?)$", RegexOptions.CultureInvariant) is { Success: true } two)
            {
                Repaired("missing comma between two spells");
                return new[] { two.Groups["a"].Value, two.Groups["b"].Value };
            }

            return new[] { item };
        }

        List<CreatureSpell> SpellItems(string list)
        {
            var spells = new List<CreatureSpell>();
            // An empty item (a stray comma before a semicolon, a misprint) is no spell.
            // A missing comma after a spell's note, before a lowercase spell name (a misprint), parts the two spells all the same.
            foreach (var item in SplitTop(list.Trim().TrimEnd(','), ", ").Where(i => i.Trim().Length > 0).SelectMany(MissingCommaAfterNote))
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

            return spells;
        }

        return new CreatureSpellcasting(tradition, kind, int.Parse(head.Groups["dc"].Value, CultureInfo.InvariantCulture),
            head.Groups["atk"].Success ? Signed(head.Groups["atk"].Value, "spell attack", unit) : null, ranks, head.Groups["fp"].Success ? int.Parse(head.Groups["fp"].Value, CultureInfo.InvariantCulture) : null);
    }

    /// <summary>The exception of a physical resistance: the materials that overcome it.</summary>
    private static readonly Regex PhysicalMaterialException = new(@"^except (?:adamantine|cold iron|silver|orichalcum)(?:(?:,| or| and) (?:adamantine|cold iron|silver|orichalcum))*$", RegexOptions.CultureInvariant);

    /// <summary>A semicolon or a closing parenthesis, then the text's first capital: a mark the trait list left behind.</summary>
    private static readonly Regex LeadingFragment = new(@"^[;)]\s*(?=[A-Z])", RegexOptions.CultureInvariant);

    /// <summary>A text that opens a sentence with a lowercase article (a misprint): "the x does y."</summary>
    private static readonly Regex LowercaseOpening = new(@"^(?:the|a|an) [a-z][^.]*\.", RegexOptions.CultureInvariant);

    /// <summary>A bold label that is a number alone: an item of a numbered list inside an ability's text.</summary>
    private static readonly Regex NumberedItem = new(@"^\d+$", RegexOptions.CultureInvariant);

    /// <summary>The one shape of a spell group with no rank that may join the group before it: lowercase spell names, each with an optional note, set apart by commas.</summary>
    private static readonly Regex NoRankGroup = new(@"^[a-z][a-z'’ -]*(?: \([^()]*\))?(?:, [a-z][a-z'’ -]*(?: \([^()]*\))?)*,?$", RegexOptions.CultureInvariant);

    [ThreadStatic]
    private static int spellGroupsJoined;

    /// <summary>
    /// A comma before a cantrip, constant or rank group (a misprint for the semicolon) read as the semicolon, only outside parentheses: a note that lists a rank ("(x, 3rd ...)") stays whole.
    /// </summary>
    public static string CommaBeforeGroupAsSemicolon(string value)
    {
        var text = new StringBuilder(value.Length);
        var depth = 0;
        for (var i = 0; i < value.Length; i++)
        {
            var ch = value[i];
            depth += ch == '(' ? 1 : ch == ')' && depth > 0 ? -1 : 0;
            if (depth == 0 && ch == ',' && i + 1 < value.Length && value[i + 1] == ' '
                && Regex.IsMatch(value[(i + 2)..], @"^(?:(?:(?:Cantrips|Constant) )?\(\d+(?:st|nd|rd|th)\)|\d+(?:st|nd|rd|th)) ", RegexOptions.CultureInvariant))
            {
                text.Append(';');
                continue;
            }

            text.Append(ch);
        }

        return text.ToString();
    }

    /// <summary>A run of words in capitals (three letters or more each) between two lowercase words of a sentence: a picture's label the page set on the paragraph's baseline.</summary>
    private static readonly Regex PictureLabelWords = new(@"(?<=\b[a-z][a-z’',;]* )[A-Z][A-Z’'-]{2,}(?: [A-Z][A-Z’'-]{2,})* (?=[a-z])", RegexOptions.CultureInvariant);

    /// <summary>A creature's paragraph without a picture's label run into one of its sentences (see <see cref="PictureLabelWords"/>); each one taken out is counted.</summary>
    public static string WithoutPictureLabelWords(string text, Action counted) => PictureLabelWords.Replace(text, _ =>
    {
        counted();
        Repaired("picture label words taken out of a creature's paragraph");
        return string.Empty;
    });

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
        string? seeAlso = null;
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
                feature.Traits.AddRange(AbilityTraitKeys(traits.Groups["traits"].Value, out seeAlso));
                rest = rest[traits.Length..];
            }
        }

        // A pointer to another ability in the trait parenthetical stays in the ability's text.
        if (seeAlso != null)
        {
            rest = (seeAlso + " " + rest).TrimEnd();
            Repaired("pointer to another ability kept as text, not a trait");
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
            // ... or by an aura's range ("60 feet."), a number.
            && (listed.Length == parts[0].Text.Length || char.IsUpper(parts[0].Text[listed.Length]) || char.IsDigit(parts[0].Text[listed.Length])))
        {
            traits.AddRange(AbilityTraitKeys(listed.Groups["traits"].Value, out var seeAlso));
            parts[0] = parts[0] with { Text = seeAlso != null ? (seeAlso + " " + parts[0].Text[listed.Length..]).TrimEnd() : parts[0].Text[listed.Length..] };
            Repaired("ability trait list read from its text's first line");
            if (parts[0].Text.Length == 0)
            {
                parts.RemoveAt(0);
            }
        }

        // A stray mark the trait list left at the text's start (a semicolon after it, a doubled closing parenthesis) is no part of the text.
        if (parts.Count > 0 && parts[0].Label.Length == 0 && LeadingFragment.Match(parts[0].Text) is { Success: true } fragment)
        {
            parts[0] = parts[0] with { Text = parts[0].Text[fragment.Length..] };
            Repaired("stray mark at an ability text's start taken off");
        }

        // A sentence of the text the book opens with a lowercase article (a misprint) opens with a capital.
        for (var i = 0; i < parts.Count; i++)
        {
            // So does a trigger's or requirement's text (it ends with no period) that opens with a lowercase determiner.
            if (LowercaseOpening.IsMatch(parts[i].Text)
                || (parts[i].Label is "Trigger" or "Requirements" or "Requirement" && Regex.IsMatch(parts[i].Text, @"^(?:the|a|an|another) [a-z]", RegexOptions.CultureInvariant)))
            {
                parts[i] = parts[i] with { Text = char.ToUpperInvariant(parts[i].Text[0]) + parts[i].Text[1..] };
                Repaired("ability text's lowercase opening article capitalized");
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

        // The book runs the lead sentence into the affliction's first label with a semicolon (or nothing): on its own line it ends as a sentence.
        static string EndSentence(string text)
        {
            var sentence = text.TrimEnd(';', ',').TrimEnd();
            if (sentence.Length > 0 && !".!?)".Contains(sentence[^1]))
            {
                sentence += ".";
                Repaired("affliction's lead sentence ended with a period");
            }

            return sentence;
        }

        var result = parts.Take(start).ToList();
        if (result.Count > 0 && result[^1].Label.Length == 0)
        {
            result[^1] = result[^1] with { Text = EndSentence(result[^1].Text) };
        }

        if (joined[..labels[0].Index].Trim() is { Length: > 0 } before)
        {
            result.Add(new LabelledText(string.Empty, EndSentence(before)));
        }

        for (var i = 0; i < labels.Count; i++)
        {
            var from = labels[i].Index + labels[i].Length;
            var to = i + 1 < labels.Count ? labels[i + 1].Index : joined.Length;
            result.Add(new LabelledText(labels[i].Groups["label"].Value, joined[from..to].Trim().TrimEnd(';', ',').Trim()));
        }

        Repaired("affliction cut into its labelled parts");
        return result;
    }
}
