using System.Text.RegularExpressions;
using Codex.ContentImport.Pdf;

namespace Codex.ContentImport.Degrees;

/// <param name="SuspectPages">One-column pages with plenty of text on both halves: a gutter was probably missed, so reading order may be garbled.</param>
/// <param name="Dropped">Sidebar and opener blocks that were split out. They are kept only for the denylist, never parsed.</param>
/// <param name="SidebarProblems">Sidebar pages where the split is not backed by the bookmarks (too few sidebars) or body text follows a dropped sidebar; a taken range must not contain one.</param>
/// <param name="RejectedTableHeaders">Two-cell block-header lines whose lines below did not line up as table rows (stat-block headers, mostly): counted, left as ordinary blocks.</param>
/// <param name="LegacyDropped">Blocks the old sidebar rule (every heading in the block-header font starts a sidebar) would have dropped on a page the new, title-based rule keeps whole. Only for the denylist, and only on pages no row takes.</param>
/// <param name="OneColumnPageNumbers">Every page with body text and no gutter; a taken range must not contain one.</param>
public sealed record BlocksResult(
    List<Block> Blocks,
    int OneColumnPages,
    int TwoColumnPages,
    int FurnitureWords,
    Dictionary<string, int> BlocksByRole,
    List<int> SuspectPages,
    List<Block>? Dropped = null,
    List<int>? OneColumnPageNumbers = null,
    int ThreeOrMoreColumnPages = 0,
    int SidebarBlocks = 0,
    int OpenerWords = 0,
    int Tables = 0,
    List<int>? SidebarProblems = null,
    int RejectedTableHeaders = 0,
    List<Block>? LegacyDropped = null,
    Dictionary<string, List<Block>>? TakenSidebars = null);

/// <summary>What the take-list and the spine tell the blocks stage about pages. Defaults: two columns everywhere and no sidebar pages.</summary>
public sealed class BlocksOptions
{
    /// <summary>The most columns a page may be split into. Pages of a taken row with <c>columns: 3</c> or more get a gutter search inside each column.</summary>
    public Func<int, int> MaxColumns { get; init; } = _ => 2;

    /// <summary>Pages covered by a "Sidebar" bookmark. Only there is a block-header run split out as a sidebar and dropped.</summary>
    public IReadOnlySet<int> SidebarPages { get; init; } = new HashSet<int>();

    /// <summary>
    /// Pages whose sidebar title is set in the section font (the monster book's key of sidebar icons): there a section-font block that is a sidebar's whole title starts that sidebar, which runs to the
    /// column's end. Only on the pages a row names (<see cref="TakeRow.SectionTitledSidebars"/>), since elsewhere a section heading may share a sidebar's title.
    /// </summary>
    public IReadOnlySet<int> SectionTitledSidebarPages { get; init; } = new HashSet<int>();

    /// <summary>How many "Sidebar" bookmarks start on each page. A sidebar page that yields fewer sidebars than that is reported in <see cref="BlocksResult.SidebarProblems"/>.</summary>
    public IReadOnlyDictionary<int, int> SidebarStarts { get; init; } = new Dictionary<int, int>();

    /// <summary>
    /// The titles of the sidebars that start on each page, one per sidebar: a bookmark called "Sidebars: X &amp; Y" is two. A page that has titles is split by them (see
    /// <see cref="BlocksStage"/>): a heading is a sidebar's only if it matches one, so an action's or a table's heading on the same page is not taken for one.
    /// A page without titles falls back to treating every heading in the block-header font as a sidebar's.
    /// </summary>
    public IReadOnlyDictionary<int, IReadOnlyList<string>> SidebarTitles { get; init; } = new Dictionary<int, IReadOnlyList<string>>();

    /// <summary>
    /// Pages whose stat tables (armor, shields, weapons) are carved out before the page is cut into columns (see <see cref="StatTables"/>), each with the column label lists a header row may carry.
    /// Only the pages a take-list row names: every other page is read as before.
    /// </summary>
    public IReadOnlyDictionary<int, IReadOnlyList<IReadOnlyList<string>>> StatTablePages { get; init; } = new Dictionary<int, IReadOnlyList<IReadOnlyList<string>>>();

    /// <summary>By page, the keys (see <see cref="SidebarTitleSet.Key"/>) of the titles of sidebars the take-list takes as rules, only on the pages of the bookmark it names (a sidebar of the same title elsewhere is not taken): their blocks are kept apart (<see cref="BlocksResult.TakenSidebars"/>) and not dropped.</summary>
    public IReadOnlyDictionary<int, IReadOnlySet<string>> TakenSidebarKeys { get; init; } = new Dictionary<int, IReadOnlySet<string>>();

    /// <summary>The keys of taken sidebar titles that more than one taken bookmark has (every class has a box of key terms): their blocks are kept under the key, an at sign and the page (see <see cref="BlocksResult.TakenSidebars"/>).</summary>
    public IReadOnlySet<string> PagedSidebarKeys { get; init; } = new HashSet<string>();

    /// <summary>
    /// Pages whose one gutter a take-list row pins by its x (see <see cref="TakeRow.GutterAt"/>): a page whose text has a wider empty band than the real gutter (a feat set around a piece of art, with a gap in
    /// every line) would otherwise be cut there and merge the two real columns' lines.
    /// </summary>
    public IReadOnlyDictionary<int, double> PinnedGutters { get; init; } = new Dictionary<int, double>();

    /// <summary>Pages that are one column with strips of two columns (see <see cref="TakeRow.Bands"/>): by page, each strip's top, bottom and gutter x.</summary>
    public IReadOnlyDictionary<int, IReadOnlyList<IReadOnlyList<double>>> Bands { get; init; } = new Dictionary<int, IReadOnlyList<IReadOnlyList<double>>>();

    /// <summary>Rectangles of a page that a picture's own text fills (see <see cref="TakeRow.ArtRegions"/>): by page, each one's left, top, right and bottom.</summary>
    public IReadOnlyDictionary<int, IReadOnlyList<IReadOnlyList<double>>> ArtRegions { get; init; } = new Dictionary<int, IReadOnlyList<IReadOnlyList<double>>>();

    /// <summary>Pages where a sidebar fills a whole column (<see cref="TakeRow.SidebarFillsColumn"/>): the text that opens the next column is the page's own, not the sidebar's continuation.</summary>
    public IReadOnlySet<int> SidebarFillsColumn { get; init; } = new HashSet<int>();

    /// <summary>The pages whose gear tables are carved out (see <see cref="GearTables"/>), with the column label lists a header row there may carry and whether the table is set in two panels.</summary>
    public IReadOnlyDictionary<int, GearPage> GearTablePages { get; init; } = new Dictionary<int, GearPage>();
}

/// <summary>A page an items row of kind gear names for its tables: the label lists a header may carry, and whether its table is set in two panels side by side.</summary>
public sealed record GearPage(IReadOnlyList<IReadOnlyList<string>> Sets, bool TwoUp);

/// <summary>
/// Stage 3: the words of each page without its furniture and openers, split into columns by the gap between them, cut into lines by baseline,
/// and into blocks by role. Columns are split per page because the furniture, and sometimes the gutter, change sides between pages.
/// Tables are rebuilt from word boxes (see <see cref="BlockReader"/>). Sidebars are split out and dropped on pages the spine marks.
/// </summary>
public static class BlocksStage
{
    /// <summary>The role of a block that lies wholly inside a rectangle of <see cref="BlocksOptions.ArtRegions"/>: the text of a picture, which no parser claims as text and the denylist hashes with the text left out.</summary>
    public const string ArtRole = "art";

    private const int SuspectWords = 20;
    /// <summary>
    /// The last cell of an entry header: the word the header sets before its rank (spell, cantrip, focus spell, ritual, feat) and the rank. A creature's title line (its name,
    /// then the kind word and its level) is the same shape: a picture's label set level with a stat line under it must not make the stat block a table.
    /// </summary>
    private static readonly Regex EntryHeaderCell = new(@"^(?:SPELL|CANTRIP|FOCUS|RITUAL|FEAT|CREATURE)\s+\d+$", RegexOptions.CultureInvariant);

    /// <summary>Roles that never become blocks: page furniture, slug text outside the page box, and production metadata. Openers are split out separately.</summary>
    private static readonly HashSet<string> Excluded = new(StringComparer.Ordinal) { "furniture", LayoutStage.OffPage, "meta" };

    private static readonly HashSet<string> SidebarRoles = new(StringComparer.Ordinal) { "block-header", "body", "tag", "icon", "display" };

    /// <summary>Body text this far (in points) left of a sidebar's own text is no longer inside it.</summary>
    private const double SidebarIndent = 4;

    /// <summary>The bold labels, in lowercase, that open a line of an action's text: the four degrees of success and the labelled lines. A sidebar of rules never starts a line with one.</summary>
    private static readonly HashSet<string> ActionLabels = new(StringComparer.Ordinal)
    {
        "critical success", "success", "failure", "critical failure", "requirements", "trigger", "frequency",
    };

    /// <summary>A block cut before its line <paramref name="at"/>: the lines above, and the lines from there on.</summary>
    private static (Block Head, Block Tail) CutBlock(Block b, int at)
    {
        var info = b.Info!;
        Block Part(int from, int to) => b with
        {
            Lines = b.Lines.GetRange(from, to - from),
            Info = info.GetRange(from, to - from),
            Left = info.Skip(from).Take(to - from).Min(x => x.Left),
            Right = info.Skip(from).Take(to - from).Max(x => x.Right),
        };

        return (Part(0, at), Part(at, b.Lines.Count));
    }

    private static readonly System.Text.RegularExpressions.Regex ActionIcon = new(@"\[(?:(?:one|two|three|free)-actions?|reaction)\]", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>
    /// The sidebars a page is known to have from the bookmarks (one title each) and which of them a heading has been found for. A heading matches a title when its letters are
    /// the title's, within two typos, or a part of it at either end (a title set across a gutter is two headings, one in each column).
    /// </summary>
    internal sealed class SidebarTitleSet
    {
        private readonly List<string> _keys;
        private readonly HashSet<int> _matched = new();

        private readonly HashSet<int> _exact;

        /// <param name="titles">The page's sidebar titles. One that starts with `=` came from splitting a bookmark on the word "and": it must match its heading exactly, not by a part of it, so a wrong split fails loudly.</param>
        public SidebarTitleSet(IEnumerable<string> titles)
        {
            var list = titles.ToList();
            _keys = list.Select(Key).ToList();
            _exact = list.Select((t, i) => t.StartsWith('=') ? i : -1).Where(i => i >= 0).ToHashSet();
        }

        /// <summary>How many of the page's sidebars no heading was found for.</summary>
        public int Missing => _keys.Count - _matched.Count;

        /// <summary>The key of the title the last heading matched: a title set across a gutter is two headings, each a part of it, and the sidebar is known by the whole.</summary>
        public string? LastKey { get; private set; }

        public bool Match(Block heading)
        {
            var key = Key(string.Join(' ', heading.Lines));
            for (var i = 0; i < _keys.Count; i++)
            {
                var title = _keys[i];
                if (key == title)
                {
                    LastKey = title;
                    _matched.Add(i);
                    return true;
                }

                if (_exact.Contains(i))
                {
                    continue;
                }

                if ((key.Length >= 8 && title.Length >= 8 && Distance(key, title) <= 2)
                    || (key.Length >= 4 && key.Length < title.Length && (title.StartsWith(key, StringComparison.Ordinal) || title.EndsWith(key, StringComparison.Ordinal))))
                {
                    LastKey = title;
                    _matched.Add(i);
                    return true;
                }
            }

            return false;
        }

        /// <summary>Like <see cref="Match"/> but only by the whole title: for a heading in a font that is not the sidebar headings' own, which a part of a title could match by chance.</summary>
        public bool MatchWhole(Block heading)
        {
            var key = Key(string.Join(' ', heading.Lines));
            for (var i = 0; i < _keys.Count; i++)
            {
                if (key == _keys[i])
                {
                    _matched.Add(i);
                    return true;
                }
            }

            return false;
        }

        public static string Key(string text) => new(SpanText.Normalize(text).Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

        private static int Distance(string a, string b)
        {
            var row = Enumerable.Range(0, b.Length + 1).ToArray();
            for (var i = 1; i <= a.Length; i++)
            {
                var diagonal = row[0];
                row[0] = i;
                for (var j = 1; j <= b.Length; j++)
                {
                    var above = row[j];
                    row[j] = Math.Min(Math.Min(row[j] + 1, row[j - 1] + 1), diagonal + (a[i - 1] == b[j - 1] ? 0 : 1));
                    diagonal = above;
                }
            }

            return row[b.Length];
        }
    }

    public static BlocksResult Run(IEnumerable<LayoutPage> pages, BlocksOptions? options = null)
    {
        options ??= new BlocksOptions();
        var blocks = new List<Block>();
        var dropped = new List<Block>();
        var takenSidebars = new Dictionary<string, List<Block>>(StringComparer.Ordinal);
        var legacy = new List<Block>();
        var oneNumbers = new List<int>();
        int one = 0, multi = 0, three = 0, furniture = 0, openerWords = 0, sidebarBlocks = 0;
        var suspect = new List<int>();
        var problems = new List<int>();
        var rejected = new int[1];
        foreach (var page in pages)
        {
            var openers = page.Words.Where(w => w.Role == "opener").ToList();
            var body = page.Words.Where(w => !Excluded.Contains(w.Role) && w.Role != "opener").ToList();
            furniture += page.Words.Count - body.Count - openers.Count;
            openerWords += openers.Count(w => !string.IsNullOrWhiteSpace(w.Text));
            if (openers.Count > 0)
            {
                dropped.AddRange(BlockReader.ColumnBlocks(page.Number, 0, openers, rejected, EntryHeaderCell));
            }

            if (options.GearTablePages.TryGetValue(page.Number, out var gearPage))
            {
                // The gear tables: carved the same way, by a reader that knows panels, headings and indented versions.
                var gear = GearTables.Carve(page.Number, page.Width, body, gearPage.Sets, gearPage.TwoUp);
                blocks.AddRange(gear.Tables);
                body = gear.Words;
            }
            else if (options.StatTablePages.TryGetValue(page.Number, out var labelSets))
            {
                // A page a row names for its stat tables: they are carved out first, before the gutter is looked for (a table spans both columns).
                var carved = StatTables.Carve(page.Number, body, labelSets);
                blocks.AddRange(carved.Tables);
                body = carved.Words;
            }

            if (body.Count == 0)
            {
                continue;
            }

            if (options.PinnedGutters.TryGetValue(page.Number, out var pin) && pin >= page.Width)
            {
                throw new DegreesException($"A gutter is pinned at x {pin} on page {page.Number}, which is {page.Width} points wide.");
            }

            if (options.Bands.TryGetValue(page.Number, out var bands))
            {
                // One column with strips of two: each strip is cut at its own gutter, and the blocks follow from the top of the page to its foot (a strip's left column before its right).
                multi++;
                blocks.AddRange(BlockReader.BandBlocks(page.Number, body, bands, rejected, EntryHeaderCell));
                continue;
            }

            var gutters = options.PinnedGutters.TryGetValue(page.Number, out var pinned) ? new List<double> { pinned } : BlockReader.FindGutters(body, page.Width, options.MaxColumns(page.Number));
            if (gutters.Count == 0)
            {
                one++;
                oneNumbers.Add(page.Number);
                var half = page.Width / 2;
                if (body.Count(w => BlockReader.Centre(w) < half) >= SuspectWords && body.Count(w => BlockReader.Centre(w) >= half) >= SuspectWords)
                {
                    suspect.Add(page.Number);
                }
            }
            else
            {
                multi++;
                if (gutters.Count >= 2)
                {
                    three++;
                }
            }

            var which = BlockReader.AssignColumns(body, gutters);
            var columns = Enumerable.Range(0, gutters.Count + 1)
                .Select(c => body.Where((_, i) => which[i] == c).ToList())
                .ToList();
            var sidebarPage = options.SidebarPages.Contains(page.Number);
            var titles = options.SidebarTitles.TryGetValue(page.Number, out var pageTitles) && pageTitles.Count > 0 ? new SidebarTitleSet(pageTitles) : null;
            var pageColumns = columns.Select((words, c) => BlockReader.ColumnBlocks(page.Number, c, words, rejected, EntryHeaderCell).ToList()).ToList();

            // The split of the page's columns, by the sidebars' titles when the page has them, or by the old rule (every heading in the block-header font starts one).
            (List<Block> Kept, List<Block> Dropped, int Runs, bool BodyAfter, List<(string Key, Block Block)> Taken) SplitPage(SidebarTitleSet? by)
            {
                var kept = new List<Block>();
                var gone = new List<Block>();
                var takenHere = new List<(string Key, Block Block)>();
                var runs = 0;
                var bodyAfter = false;
                var endedInside = false;
                foreach (var found in pageColumns)
                {
                    var split = SplitSidebars(found, endedInside && !options.SidebarFillsColumn.Contains(page.Number), by, options.TakenSidebarKeys.GetValueOrDefault(page.Number), takenHere, options.SectionTitledSidebarPages.Contains(page.Number));
                    endedInside = split.EndsInside;
                    gone.AddRange(split.Dropped);
                    runs += split.Runs;
                    bodyAfter |= split.BodyAfter;
                    kept.AddRange(split.Kept);
                }

                return (kept, gone, runs, bodyAfter, takenHere);
            }

            if (!sidebarPage)
            {
                blocks.AddRange(pageColumns.SelectMany(c => c));
                continue;
            }

            var result = SplitPage(titles);
            var flagged = result.BodyAfter || (titles != null ? titles.Missing > 0 : result.Runs < options.SidebarStarts.GetValueOrDefault(page.Number));
            if (titles != null && titles.Missing > 0)
            {
                // A heading did not match its sidebar's title (a title that differs from its heading): the page is flagged, so no taken range may hold it, and its sidebars are
                // split out by the old rule, which hashes more of the left-out text for the denylist, never less.
                result = SplitPage(null);
            }
            else if (titles != null)
            {
                // What the old rule would have dropped from this page is kept for the denylist: a sidebar or a box that no bookmark names, on a page no row takes, must still be
                // hashed as left-out text (the split by titles keeps it as the page's own).
                // A sidebar the take-list takes is an entry's text, not left out: the old rule would drop it too, so its blocks are left off here.
                var takenHere = result.Taken.Select(t => TakenBlockKey(t.Block)).ToHashSet(StringComparer.Ordinal);
                legacy.AddRange(SplitPage(null).Dropped.Where(b => !takenHere.Contains(TakenBlockKey(b))));
            }

            blocks.AddRange(result.Kept);
            dropped.AddRange(result.Dropped);
            sidebarBlocks += result.Dropped.Count;
            foreach (var group in result.Taken.GroupBy(t => t.Key, StringComparer.Ordinal))
            {
                // One sidebar, once: a second set of blocks under one key (the sidebar is split over two pages, or the bookmark's pages hold two of that title) fails instead of replacing the first.
                // A title the take-list takes on more than one bookmark (a box every class has) is kept under its key and its page, so each is found by the page it starts on.
                var storeKey = options.PagedSidebarKeys.Contains(group.Key) ? group.Key + "@" + page.Number.ToString(System.Globalization.CultureInfo.InvariantCulture) : group.Key;
                if (!takenSidebars.TryAdd(storeKey, group.Select(t => t.Block).ToList()))
                {
                    throw new DegreesException("A sidebar the take-list takes was found twice (on page " + page.Number + "), so it is not known which is meant.");
                }
            }

            // Every sidebar bookmark that starts on this page must have found a heading, and body text must not run straight on from one.
            if (flagged)
            {
                problems.Add(page.Number);
            }
        }

        if (options.ArtRegions.Count > 0)
        {
            for (var i = 0; i < blocks.Count; i++)
            {
                if (options.ArtRegions.TryGetValue(blocks[i].Page, out var regions) && regions.Any(r => InRegion(blocks[i], r)))
                {
                    blocks[i] = blocks[i] with { Role = ArtRole };
                }
            }
        }

        // A sidebar the take-list takes is an entry's text, never left-out text: none of its blocks may also be among the dropped ones (what the denylist hashes), by either split of its page.
        var takenKeys = takenSidebars.Values.SelectMany(v => v).Select(TakenBlockKey).ToHashSet(StringComparer.Ordinal);
        if (dropped.Concat(legacy).Any(b => takenKeys.Contains(TakenBlockKey(b))))
        {
            throw new DegreesException("A block of a sidebar the take-list takes is also among the blocks left out, so the denylist would hash the text of an entry.");
        }

        var byRole = blocks.GroupBy(b => b.Role).ToDictionary(g => g.Key, g => g.Count());
        return new BlocksResult(blocks, one, multi, furniture, byRole, suspect, dropped, oneNumbers, three, sidebarBlocks, openerWords, blocks.Count(b => b.Role == "table"), problems, rejected[0], legacy, takenSidebars);
    }

    /// <summary>Where a block is and what it opens with: the same block, found again by a second split of its page (a cut block is a new object).</summary>
    private static string TakenBlockKey(Block b) => string.Join('|', b.Page, b.Column, b.Role, b.Left.ToString("F1", System.Globalization.CultureInfo.InvariantCulture), b.Top.ToString("F1", System.Globalization.CultureInfo.InvariantCulture), b.Lines.Count > 0 ? b.Lines[0] : string.Empty);

    /// <summary>True when a block lies wholly inside a rectangle given as <c>[left, top, right, bottom]</c>.</summary>
    private static bool InRegion(Block block, IReadOnlyList<double> region) =>
        region.Count == 4 && block.Left >= region[0] && block.Top <= region[1] && block.Right <= region[2] && block.Bottom >= region[3];

    /// <summary>
    /// A sidebar starts at a heading in the block-header font and runs through the structured-text blocks after it, up to the first block of any other role.
    /// It is only looked for on pages a "Sidebar" bookmark covers.
    /// </summary>
    private static (List<Block> Kept, List<Block> Dropped, int Runs, bool BodyAfter, bool EndsInside) SplitSidebars(List<Block> blocks, bool previousColumnEndedInside, SidebarTitleSet? titles,
        IReadOnlySet<string>? takenKeys = null, List<(string Key, Block Block)>? taken = null, bool sectionTitles = false)
    {
        var kept = new List<Block>();
        var gone = new List<Block>();
        var runs = 0;
        var left = double.NaN;

        var inside = false;
        var afterEntryTitle = false;
        var sectionTitled = false;

        // A sidebar the take-list takes (see TakeRow.Sidebars) is not dropped: its blocks, its title among them, are kept apart under the title's key.
        string? takingKey = null;
        void Drop(Block dropped)
        {
            if (takingKey != null && taken != null)
            {
                taken.Add((takingKey, dropped));
            }
            else
            {
                gone.Add(dropped);
            }
        }

        // A column that opens with body text straight after a column that ended inside a sidebar is that sidebar's continuation, which has no heading to find.
        var bodyAfter = previousColumnEndedInside && blocks.Count > 0 && blocks[0].Role == "body";
        for (var i = 0; i < blocks.Count; i++)
        {
            var b = blocks[i];
            if (titles == null)
            {
                // No sidebar title is known for the page: every heading in the block-header font starts a sidebar, which runs on through structured text.
                if (b.Role == "block-header" || (inside && SidebarRoles.Contains(b.Role)))
                {
                    if (!inside)
                    {
                        runs++;
                    }

                    inside = true;
                    gone.Add(b);
                    continue;
                }

                inside = false;
                kept.Add(b);
                continue;
            }

            // With the sidebars' titles known, a heading is a sidebar's only when it matches one of them. Any other heading in the block-header font is the page's own: an action's
            // (an action icon in the line, or a trait line right below), a table's or a subsection's. A sidebar's own subheadings are not title matches but sit inside it.
            var next = i + 1 < blocks.Count ? blocks[i + 1].Role : string.Empty;
            if (sectionTitled)
            {
                Drop(b); // the rest of the column under a sidebar title in the section font
                continue;
            }

            if (sectionTitles && b.Role == "section" && titles.MatchWhole(b))
            {
                // A box whose title is set in the section font (the monster book's key of sidebar icons, its labels in the entry-header font): it runs to the column's end.
                sectionTitled = true;
                inside = true;
                var key = SidebarTitleSet.Key(string.Join(' ', b.Lines));
                takingKey = takenKeys != null && takenKeys.Contains(key) ? key : null;
                Drop(b);
                continue;
            }

            if (b.Role == "entry-header" && titles.MatchWhole(b))
            {
                // A sidebar whose title is set in the entry-header font (the sample characters of a class's pages): it starts at the heading that is its whole title.
                inside = true;
                left = double.NaN;
                var key = SidebarTitleSet.Key(string.Join(' ', b.Lines));
                takingKey = takenKeys != null && takenKeys.Contains(key) ? key : null;
                Drop(b);
                afterEntryTitle = true;
                continue;
            }

            if (afterEntryTitle)
            {
                // The line under such a title names the sample's build, set in capitals in the block-header font: part of the sidebar, though it matches no title.
                afterEntryTitle = false;
                if (b.Role == "block-header" && !IsActionHeader(blocks, i))
                {
                    Drop(b);
                    continue;
                }
            }

            if (b.Role == "block-header")
            {
                // An action's heading is the page's own whatever its letters are: tested before the titles, so a short action name that is part of a sidebar's title is not taken for it.
                if (IsActionHeader(blocks, i))
                {
                    // An action box a taken sidebar reproduces (set in as the sidebar's own text is) stays with the sidebar; the page's own text is set at the column's edge.
                    if (inside && takingKey != null && !double.IsNaN(left) && b.Left >= left - SidebarIndent)
                    {
                        Drop(b);
                        continue;
                    }

                    inside = false;
                    kept.Add(b);
                    continue;
                }

                if (titles.Match(b))
                {
                    inside = true;
                    left = double.NaN;
                    var key = titles.LastKey ?? SidebarTitleSet.Key(string.Join(' ', b.Lines));
                    takingKey = takenKeys != null && takenKeys.Contains(key) ? key : null;
                    Drop(b);
                    continue;
                }

                // A sidebar's subheadings are set in title case; the page's own headings (an action's, a table's caption) and the sidebars' titles are set in capitals.
                if (inside && !IsActionHeader(blocks, i) && b.Lines.Any(l => l.Any(char.IsLower)) && next is "body" or "block-header" or "")
                {
                    Drop(b); // a subheading of the sidebar
                    continue;
                }

                inside = false;
                kept.Add(b);
                continue;
            }

            if (inside && SidebarRoles.Contains(b.Role))
            {
                // A body line that opens with a bold label an action's text has (a degree of success, a requirements line) is the page's own text going on after the sidebar,
                // even when the sidebar's text is set at the column's edge too (so the indent test cannot see the end). The block is cut there.
                var setIn = b.Role == "body" && !double.IsNaN(left) && b.Left < left - SidebarIndent; // already at the page's own edge: the indent test below ends the sidebar before this block
                // Not in a sidebar the take-list takes: its own degrees of success (a counteract sidebar's) are its text, and the indent test below ends it.
                var label = b.Role == "body" && b.Info != null && !setIn && takingKey == null ? Enumerable.Range(0, b.Lines.Count).Where(k => ActionLabels.Contains(SpanText.Normalize(b.Info[k].Label).Trim().ToLowerInvariant())).Cast<int?>().FirstOrDefault() : null;
                if (label is { } at)
                {
                    inside = false;
                    if (at > 0)
                    {
                        var (head, tail) = CutBlock(b, at);
                        Drop(head);
                        kept.Add(tail);
                    }
                    else
                    {
                        kept.Add(b);
                    }

                    continue;
                }

                if (double.IsNaN(left) && b.Role == "body")
                {
                    // A single line at the top of a column that follows one that ended inside the sidebar is no guide to where the sidebar's text is set in: it is the end of a
                    // sentence that ran over from the other column, set at its own place.
                    if (!(i <= 1 && previousColumnEndedInside && b.Lines.Count == 1))
                    {
                        left = b.Left;
                    }
                }
                else if (b.Role == "body" && b.Left < left - SidebarIndent)
                {
                    // Body text at the column's edge, left of where the sidebar's text is set in: the page's own text going on after the sidebar.
                    inside = false;
                    kept.Add(b);
                    continue;
                }

                Drop(b);
                continue;
            }

            inside = false;
            kept.Add(b);
        }

        // A box titled in the section font runs to its column's end and no further: it does not go on into the next column.
        return (kept, gone, runs, bodyAfter, inside && !sectionTitled);
    }

    /// <summary>
    /// True for the heading of an action: a heading in the block-header font with an action icon in it, or with a trait line (a block in the tag font) right below it.
    /// A sidebar's heading has neither.
    /// </summary>
    internal static bool IsActionHeader(IReadOnlyList<Block> blocks, int index) =>
        blocks[index].Role == "block-header"
        && (blocks[index].Lines.Any(l => ActionIcon.IsMatch(l)) || (index + 1 < blocks.Count && blocks[index + 1].Role == "tag"));
}
