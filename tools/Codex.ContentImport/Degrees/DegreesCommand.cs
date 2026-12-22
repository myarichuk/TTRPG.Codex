using System.Text;
using System.Text.Json;
using Codex.ContentImport.Pdf;
using UglyToad.PdfPig;

namespace Codex.ContentImport.Degrees;

/// <summary>
/// The <c>degrees</c> command: a local-only importer for two licensed books. Stages 1 to 5 leave JSON in the work folder, outside the git work tree, for a
/// reviewer; <c>--out</c> writes the pack for the approved take-list rows and <c>--check</c> compares it with what a fresh run would write.
/// Everything printed is a message written here, a count or a position. A file name, a path, a library exception message or book
/// text never reaches the output: an unexpected failure prints the exception type only.
/// </summary>
public static class DegreesCommand
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };

    public static int Run(string[] args, TextWriter output, TextWriter error)
    {
        var options = DegreesOptions.Parse(args);
        if (options == null)
        {
            error.WriteLine(DegreesOptions.Usage);
            return 2;
        }

        try
        {
            PathGuard.EnsureOutsideGitTree(options.Pdf, "--pdf");
            PathGuard.EnsureOutsideGitTree(options.Work, "--work");
            if (!File.Exists(options.Pdf))
            {
                throw new DegreesException("--pdf does not name a file.");
            }

            var config = BooksConfig.Embedded();
            // The committed take-list, redaction, denylist and allowlist files are validated before anything is read, so a malformed one fails the run here.
            var take = TakeList.Embedded();
            var redactions = RedactionTable.Embedded();
            Denylist.Embedded();
            Allowlist.Embedded();
            var book = config.Books.GetValueOrDefault(options.Book) ?? throw new DegreesException($"No fingerprint is committed for book {options.Book}.");
            PdfDocument doc;
            try
            {
                doc = PdfDocument.Open(options.Pdf);
            }
            catch (Exception)
            {
                throw new DegreesException("--pdf could not be read as a PDF.");
            }

            using (doc)
            {
                var spine = SpineStage.Run(doc);
                if (!CheckFingerprint(doc, spine, book, output))
                {
                    error.WriteLine("different printing; re-review every chapter");
                    return 1;
                }

                if (options.Action == "fingerprint")
                {
                    return 0;
                }

                if (options.Action == "notice")
                {
                    return ReportNotice(NoticeCheck.Run(doc, spine, book), output, error);
                }

                if (options.Action == "denylist")
                {
                    return RunDenylist(doc, spine, BooksConfig.Fonts(), take, options, output);
                }

                var code = RunStages(doc, spine, BooksConfig.Fonts(), options.Work, output, error, take, options.Book, redactions, options.Out, options.Check);
                return code != 0 ? code : ReportNotice(NoticeCheck.Run(doc, spine, book), output, error);
            }
        }
        catch (PdfImportException ex)
        {
            error.WriteLine(ex.Message);
            return 1;
        }
        catch (Exception ex)
        {
            error.WriteLine($"degrees failed: {ex.GetType().Name}");
            return 1;
        }
    }

    /// <summary>Stages 1 to 3 into <paramref name="work"/>. The work folder and every file in it are checked against the git tree first.</summary>
    public static int RunStages(PdfDocument doc, IReadOnlyList<SpineNode> spine, FontRoles roles, string work, TextWriter output, TextWriter error) =>
        RunStages(doc, spine, roles, work, output, error, null, string.Empty, null, null, false);

    /// <summary>
    /// Stages 1 to 3 and, when the take-list has rows for <paramref name="book"/>, stages 4 and 5: the ranges, the entries, the redaction and the report.
    /// With <paramref name="packDir"/> the pack is written (or, with <paramref name="check"/>, compared) for the approved rows.
    /// </summary>
    public static int RunStages(PdfDocument doc, IReadOnlyList<SpineNode> spine, FontRoles roles, string work, TextWriter output, TextWriter error,
        TakeList? take, string book, RedactionTable? redactions, string? packDir, bool check)
    {
        PathGuard.EnsureOutsideGitTree(work, "--work");
        Directory.CreateDirectory(work);
        Write(work, "spine.json", spine);
        // A reviewer's aid in the work folder only: one line per bookmark (depth, pages, sidebar mark, title), indented by depth.
        WriteText(work, "spine.txt", string.Concat(spine.Select(n => $"{new string(' ', n.Depth * 2)}{n.Depth} p{n.PageStart}-{n.PageEnd}{(n.Sidebar ? " sidebar" : string.Empty)} | {n.Title}\n")));
        output.WriteLine($"spine: {spine.Count} bookmarks, {spine.Count(n => n.Sidebar)} sidebar bookmarks");

        var layout = LayoutStage.Run(doc, roles);
        Write(work, "layout.json", layout.Pages);
        output.WriteLine($"layout: {layout.Pages.Sum(p => p.Words.Count)} words, {layout.Letters} letters; letters by role: " +
            string.Join(", ", layout.LettersByRole.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => $"{k.Key} {k.Value}")));
        if (layout.Unclassified.Count > 0)
        {
            // The font names go to a file in the work folder, not to the console: one of them contains the trademark.
            Write(work, "unclassified-fonts.json", layout.Unclassified);
            for (var i = 0; i < layout.Unclassified.Count; i++)
            {
                var u = layout.Unclassified[i];
                error.WriteLine($"unclassified font #{i + 1}: {u.Size}pt, {u.Letters} letters, first pages {string.Join(",", u.FirstPages)}");
            }

            error.WriteLine($"{layout.Unclassified.Sum(u => u.Letters)} letters have no font role; see unclassified-fonts.json in the work folder and add rules to degrees-fonts.yaml.");
            return 1;
        }

        var rows = take?.For(book).ToList() ?? new List<TakeRow>();
        var blocks = BlocksStage.Run(layout.Pages, ImportPipeline.OptionsFor(spine, rows));
        Write(work, "blocks.json", blocks.Blocks);
        // A reviewer's aid in the work folder only: one line per block (page, column, role, its lines), so a page can be read without the JSON.
        WriteText(work, "blocks.txt", string.Concat(blocks.Blocks.Select(b => $"p{b.Page} c{b.Column} {b.Role} [{b.Left:0},{b.Top:0}] | {string.Join(" / ", b.Lines)}\n")));
        output.WriteLine($"blocks: {blocks.Blocks.Count} blocks ({string.Join(", ", blocks.BlocksByRole.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => $"{k.Key} {k.Value}"))}); " +
            $"{blocks.TwoColumnPages} multi-column pages ({blocks.ThreeOrMoreColumnPages} with three or more), {blocks.OneColumnPages} one-column pages, " +
            $"{blocks.FurnitureWords} furniture or off-page words dropped, {blocks.OpenerWords} opener words and {blocks.SidebarBlocks} sidebar blocks split out; " +
            $"{blocks.Tables} table(s) rebuilt, {blocks.RejectedTableHeaders} two-cell header(s) whose lines did not line up were left as blocks");
        if (blocks.SidebarProblems is { Count: > 0 })
        {
            // Pages where a sidebar bookmark's heading was not found (or body text follows a sidebar): its text is kept as the page's own. Harmless in text no row takes, but the denylist hashes less.
            output.WriteLine($"warning: {blocks.SidebarProblems.Count} sidebar page(s) where the split is not backed by the bookmarks: {string.Join(",", blocks.SidebarProblems)}");
        }

        if (blocks.SuspectPages.Count > 0)
        {
            output.WriteLine($"warning: {blocks.SuspectPages.Count} one-column page(s) have text on both halves and may read out of order: {string.Join(",", blocks.SuspectPages)}");
        }

        if (rows.Count == 0)
        {
            if (packDir != null)
            {
                throw new DegreesException("--out: the take-list has no rows for this book.");
            }

            return 0;
        }

        if (packDir != null)
        {
            // The pack folder sits at <system>/packs/<pack>, and the system's own declaration decides each target's folder.
            var systemFile = Path.Combine(Path.GetFullPath(packDir), "..", "..", "system.yaml");
            if (!File.Exists(systemFile))
            {
                throw new DegreesException("--out: no system.yaml two folders above the pack folder, so the take-list's targets cannot be checked.");
            }

            new TakeList { Rows = rows }.CheckAgainstSystem(File.ReadAllText(systemFile));
        }

        // The ids of the pack as committed: an id that has shipped keeps its entry when a later chapter brings another with the same name.
        // The monster book's pack sits beside the player book's: what that pack holds is not repeated (its folder beside --out, or the committed one).
        var other = book == "mc" ? ImportPipeline.ReadOtherPack(packDir != null && Directory.Exists(Path.Combine(Path.GetFullPath(packDir), "..", "rules-core")) ? Path.Combine(Path.GetFullPath(packDir), "..", "rules-core") : PackEmitter.CommittedPackDir()) : null;
        if (other is { Count: 0 })
        {
            throw new DegreesException("A run of the monster book needs the player book's pack beside it, and none was found.");
        }

        var result = ImportPipeline.Run(blocks, spine, rows, redactions ?? RedactionTable.Embedded(), book, StableIds(packDir), otherPack: other);
        Write(work, "entries.json", result.Parsed);
        // A reviewer's aid in the work folder only: one line per parsed entry (chapter, type, id, action cost, traits, parts), so a row's output can be checked without the JSON.
        WriteText(work, "entries.txt", string.Concat(result.Parsed.Select(e => $"{e.Chapter} | {e.Type} | {e.Id} | {e.Actions} | {string.Join(",", e.Traits)} | {e.Parts.Count} part(s): {string.Join(" / ", e.Parts.Select(p => p.Label.Length > 0 ? p.Label : "-"))}\n")));
        // A reviewer's aid in the work folder only (never in the pack): every piece a redaction row may name, with its hash and length, so a row is written from the real span.
        Write(work, "spans.json", result.Parsed.SelectMany(e => e.RedactionFields().SelectMany(f => RedactionStage.Pieces(SpanText.Normalize(f.Value))
            .Select((p, k) => new { entry = e.Id, entryHash = SpanText.Sha256(e.Id), field = f.Key, piece = k, sha256 = SpanText.Sha256(SpanText.Normalize(f.Value).Substring(p.Start, p.Length)), length = p.Length, text = SpanText.Normalize(f.Value).Substring(p.Start, p.Length) }))).ToList());
        // The same pieces one to a line (entry, the hash of its id, field, piece, hash, length, text), so a reviewer can read them by line in the work folder.
        WriteText(work, "spans.txt", string.Concat(result.Parsed.SelectMany(e => e.RedactionFields().SelectMany(f => RedactionStage.Pieces(SpanText.Normalize(f.Value))
            .Select((p, k) => $"{e.Id} | {SpanText.Sha256(e.Id)} | {f.Key} | {k} | {SpanText.Sha256(SpanText.Normalize(f.Value).Substring(p.Start, p.Length))} | {p.Length} | {SpanText.Normalize(f.Value).Substring(p.Start, p.Length)}\n")))));
        Write(work, "redacted.json", result.Final);
        var files = PackEmitter.Files(result.Final.Where(e => e.Approved), result.Report);
        WriteText(work, PackEmitter.ReportFile, files[PackEmitter.ReportFile]);
        output.WriteLine($"take-list: {result.Ranges.Count} range(s) in {rows.Count} row(s), {rows.Count(r => r.Approved)} approved; every block in them is claimed");
        output.WriteLine($"entries: {result.Parsed.Count} parsed, {result.Final.Count} after redaction ({result.Final.Count(e => e.Approved)} approved); " + result.Redaction);
        if (result.OtherPack is { } cross)
        {
            output.WriteLine($"other pack: traits it holds read once ({cross.TraitsSame} in the same words, {cross.TraitsDiffering} worded otherwise there), {cross.RitualsHeld} ritual(s) and {cross.LanguagesHeld} language(s) it holds not repeated, {cross.Suffixed} id(s) it gives another type took their type as a suffix");
        }

        foreach (var range in result.Ranges.Where(r => r.Row.Parser == "terms").GroupBy(r => r.RowNumber))
        {
            var scans = range.Select(r => EntriesStage.ScanTerms(r.BlocksIn(blocks), r.Row.ArtLabels)).ToList();
            output.WriteLine($"terms ({range.First().Row.Chapter}): {scans.Sum(s => s.Definitions.Count)} definitions = {range.Sum(r => EntriesStage.BoldLineStarts(r.BlocksIn(blocks), r.Row.ArtLabels))} bold line starts at a block's edge = {result.Parsed.Count(e => e.RowNumber == range.Key) + (range.First().Row.Target == "trait" ? (result.OtherPack?.TraitsSame ?? 0) + (result.OtherPack?.TraitsDiffering ?? 0) : 0)} entries (with those read once); {scans.Sum(s => s.KnownLabels)} labels of an ability's text at line starts; {scans.Sum(s => s.ReadPast)} heading or lead block(s) read past; {scans.Sum(s => s.ArtLabels)} art label(s) skipped");
        }
        foreach (var range in result.Ranges.Where(r => r.Row.Parser == "statblocks").GroupBy(r => r.RowNumber))
        {
            var scans = range.Select(r => EntriesStage.ScanStatBlocks(r.BlocksIn(blocks), r.Row.TemplateHeadings)).ToList();
            var units = scans.SelectMany(s => s.Units).ToList();
            output.WriteLine($"statblocks ({range.First().Row.Chapter}): {units.Count} title lines = {units.Count(u => u.Tags.Count == 1)} trait lines = {result.Parsed.Count(e => e.RowNumber == range.Key && e.Type == "creature")} creatures; " +
                $"{scans.Sum(s => s.Families)} family heading(s), {scans.Sum(s => s.Headings)} creature heading(s), {units.Count(u => u.Heading != null && EntriesStage.StatBlockName(u) != EntriesStage.TitleCaseOf(u.TitleName))} named by the plain half of their heading; " +
                $"{scans.Sum(s => s.Templates?.Count ?? 0)} template or ability-list section(s) = {result.Parsed.Count(e => e.RowNumber == range.Key && e.Type == "rule")} rule entries; " +
                $"read past: {scans.Sum(s => s.Sidebars)} sidebar(s), {scans.Sum(s => s.ArtLabels)} art label(s), {scans.Sum(s => s.Subheadings)} lore sub-heading(s), {scans.Sum(s => s.Others)} item or hazard stat block(s), {scans.Sum(s => s.ListlessSections)} section(s) with no ability list (an item's curse, a religion's benefits), {scans.Sum(s => s.Orphans)} heading(s) with no stat block");
        }

        if (result.Creatures is { } cc)
        {
            output.WriteLine($"creatures: {cc.StatBlocks} stat blocks; abilities {cc.Interaction} interaction, {cc.Defense} defense, {cc.Offense} offense ({cc.AbilitiesLinked} linked to a universal ability); {cc.Strikes} Strikes ({cc.RidersNamed} rider(s) naming an ability, {cc.RidersUnresolved} of unapproved creatures unresolved); languages {cc.LanguagesKept} kept, {cc.LanguagesFiltered} filtered out, {cc.LanguageNotes} note(s) dropped; " +
                $"spells {cc.SpellsLinked} linked, {cc.SpellsText} as text; {cc.WithDescription} with a description, {cc.WithoutDescription} without ({cc.SettingDescriptions} of them taken off as mostly setting text; {cc.SettingSentencesCut} setting sentence(s) taken out of the others); {cc.UnapprovedMisses} spell link(s) of unapproved creatures that a redaction row left pointing at nothing; {cc.TraitsStripped} trait key(s) a row dropped taken off; {ImportPipeline.LastUnknownTraitsDropped} stat block(s) with a trait no glossary defines dropped by a row; {cc.TemplateTraitsStripped} trait key(s) no glossary defines that a template of the row grants taken off; {ImportPipeline.LastRespelled} spell link(s) moved to a renamed spell's id; {result.Parsed.Where(e => e.Creature != null).Sum(e => e.Creature!.PictureLabels)} picture label line(s) left out of stat lines; {cc.BookRefs} book reference(s) taken out; {ImportPipeline.LastOwnNamesSaid} coined name word(s) of ability text said by the shipped name; {result.Parsed.Where(e => e.Type == "creature").SelectMany(e => e.Features).Count(f => f.BookName != null)} ability name(s) the row says in other words");
            var loreDropped = EntriesStage.TakeLoreSkillsDropped();
            // A reviewer's aid in the work folder only: the subjects of the Lore skills dropped because a denylist holds them.
            WriteText(work, "lore-skills-dropped.txt", string.Concat(loreDropped.Select(s => s + "\n")));
            output.WriteLine($"creature parts left out: {EntriesStage.TakePagePointersDropped()} page pointer(s) read as an ability's trait taken out; {loreDropped.Count} lore skill(s) of {loreDropped.Distinct(StringComparer.Ordinal).Count()} subject(s) whose subject a denylist holds dropped; {EntriesStage.TakeSensesDropped()} sense(s) whose name a denylist holds dropped");
            var repairs = EntriesStage.TakeRepairs();
            output.WriteLine("stat block repairs: " + (repairs.Count == 0 ? "none" : string.Join("; ", repairs.OrderBy(r => r.Key, StringComparer.Ordinal).Select(r => $"{r.Value} {r.Key}")))
                + $"; {ImportPipeline.LastKindWordsSwallowed} kind word(s) after a coined name not said twice");
            output.WriteLine($"level table: {cc.TableVerified} stat block(s) found under their own level, {cc.TableUnverified} not found under a level");
            // Reviewer's aids in the work folder only: the stat blocks the level table did not confirm, and the links of unapproved creatures that point at nothing.
            WriteText(work, "level-table-unverified.txt", string.Concat((ImportPipeline.LastUnverified ?? new List<string>()).Select(id => id + "\n")));
            WriteText(work, "creature-misses.txt", string.Concat(ImportPipeline.LastMisses.Concat(ImportPipeline.LastRiders).Select(m => m + "\n")));
            if (cc.Names is { } names)
            {
                output.WriteLine($"creature names: {names.Words} name word(s); {names.Kinds} written in lowercase {ImportPipeline.KindAfter} times or more, {names.Rare} fewer times, {names.Never} only in headings or at a sentence's start, {names.Failures.Count} only ever capitalized mid-sentence (review list); {names.FamiliesDropped} family title(s) left off ({names.FamilyWordsFailed} word(s) that are no kind)");
                // A reviewer's aid in the work folder only: the creatures whose name has a word that is no kind, by id and the hash of the id, for the rename and drop rows.
                WriteText(work, "creature-names-review.txt", string.Concat(names.Failures.Select(f => $"{f.EntryId} | {SpanText.Sha256(f.EntryId)} | {f.Word}\n")));
            }

            // A reviewer's aid in the work folder only: each creature ability's name with the hash a `featureNames` key of the statblocks row takes (so the take-list never holds the word).
            // Every name is listed: an ability name is checked against the allowlist like prose, so any of its words may need a row.
            WriteText(work, "creature-ability-names.txt", string.Concat(result.Parsed.Where(e => e.Type == "creature").SelectMany(e => e.Features.Select(f => f.BookName ?? f.Name))
                .Distinct(StringComparer.Ordinal)
                .Select(n => $"{n} | {Denylist.Hash(n.ToLowerInvariant())}\n")));
            // The same for each Strike's name (a `featureNames` key renames a Strike named for a coined weapon too).
            WriteText(work, "creature-strike-names.txt", string.Concat(result.Parsed.Where(e => e.Type == "creature").SelectMany(e => e.Raw.Where(r => r.Label == "strikes"))
                .SelectMany(r => System.Text.RegularExpressions.Regex.Matches(r.Text, @"\{ name: ""(?<name>[^""]+)""").Select(m => m.Groups["name"].Value))
                .Distinct(StringComparer.Ordinal)
                .Select(n => $"{n} | {Denylist.Hash(n.ToLowerInvariant())}\n")));
            // A reviewer's aid in the work folder only: the pieces of the creatures' ability texts (as spans.txt has them) that say a word a committed denylist holds, or a coined heading
            // word of any creature of the run (a word of its title line or heading that its shipped name does not say), so the rows for them are written from the real span.
            var deniedWords = Denylist.Embedded();
            var creatureList = result.Parsed.Where(e => e.Type == "creature").OrderBy(e => e.Chapter, StringComparer.Ordinal).ToList();
            var coinedHeadingWords = creatureList.SelectMany(c => (c.Creature?.TableKeys ?? new List<string>()).SelectMany(PackWordCheck.Words).Select(w => w.ToLowerInvariant())
                .Where(w => w.Length > 1 && !PackWordCheck.Words(c.Name).Any(n => n.Equals(w, StringComparison.OrdinalIgnoreCase)))).ToHashSet(StringComparer.Ordinal);
            WriteText(work, "creature-ability-flags.txt", string.Concat(creatureList.SelectMany(e => e.RedactionFields().Where(f => f.Key.StartsWith("feature:", StringComparison.Ordinal))
                .SelectMany(f => RedactionStage.Pieces(SpanText.Normalize(f.Value)).Select(p => (f.Key, Text: SpanText.Normalize(f.Value).Substring(p.Start, p.Length))))
                .Select(x => (x.Key, x.Text, Hits: PackWordCheck.Words(x.Text).Select(w => w.ToLowerInvariant().TrimEnd('\'', '’')).Where(w => deniedWords.Contains(Denylist.Hash(w)) || coinedHeadingWords.Contains(w) || (w.EndsWith('s') && coinedHeadingWords.Contains(w[..^1]))).Distinct().ToList()))
                .Where(x => x.Hits.Count > 0)
                .Select(x => $"{e.Id} | {SpanText.Sha256(e.Id)} | {x.Key} | {SpanText.Sha256(x.Text)} | {x.Text.Length} | {string.Join(",", x.Hits)} | {x.Text}\n"))));
            // A reviewer's aid in the work folder only: the name, family, description, spell-note and Lore-subject pieces of the creatures, as spans.txt has them.
            // Ordered by row (chapter), so one batch's creatures can be read together.
            WriteText(work, "creature-descriptions.txt", string.Concat(result.Parsed.Where(e => e.Type == "creature").OrderBy(e => e.Chapter, StringComparer.Ordinal).SelectMany(e => e.RedactionFields().Where(f => f.Key is "name" or "family" or "description" || f.Key.StartsWith("spell-note:", StringComparison.Ordinal) || f.Key.StartsWith("lore-skill:", StringComparison.Ordinal)).SelectMany(f => RedactionStage.Pieces(SpanText.Normalize(f.Value))
                .Select((p, k) => $"{e.Id} | {SpanText.Sha256(e.Id)} | {f.Key} | {k} | {SpanText.Sha256(SpanText.Normalize(f.Value).Substring(p.Start, p.Length))} | {p.Length} | {SpanText.Normalize(f.Value).Substring(p.Start, p.Length)}\n")))));
        }

        if (result.Ranges.Any(r => r.Row.Parser == "actions"))
        {
            var counts = ImportPipeline.CheckActionCounts(spine, blocks, result.Ranges, result.Parsed);
            output.WriteLine($"actions: {counts.Children} bookmark children = {counts.Units} headings in the ranges; {counts.Headers} action headings, {counts.TraitLines} trait lines, {counts.Icons} action icons; {counts.EmptyGroups} group heading(s) with no text of their own make no rule; " +
                $"the overview table lists {counts.TableNames} (name, proficiency) pairs, and the parsed actions have the same");
        }

        if (result.Ranges.Any(r => r.Row.Sidebars.Count > 0))
        {
            var sidebars = ImportPipeline.CheckSidebarDegrees(blocks, result.Ranges, result.Parsed);
            output.WriteLine($"taken sidebars: {blocks.TakenSidebars?.Count ?? 0} kept apart, with {sidebars.Labels} degree labels at line starts = {sidebars.Degrees} degree sections of their entries");
        }

        foreach (var range in result.Ranges.Where(r => r.Row.TailLanguages))
        {
            var (languages, notes, continuations) = EntriesStage.ScanLanguages(blocks.Blocks.Skip(range.End).Take(range.TailEnd - range.End).ToList());
            output.WriteLine($"languages: {languages.Count} read in the section's tables ({string.Join(", ", languages.GroupBy(l => l.Rarity).Select(g => $"{g.Count()} {g.Key}"))}); {notes} note(s) read past, {continuations} line(s) that ended the last row's second column joined to it");
        }

        if (result.Ranges.Any(r => r.Row.SidebarTraits.Count > 0))
        {
            var traits = ImportPipeline.CheckSidebarTraits(blocks, spine, result.Ranges, result.Parsed);
            output.WriteLine($"sidebar definitions: {traits.Read} read in {traits.Sidebars} sidebars = {traits.Taken} entries ({traits.Rules} rules) + {traits.Repeated} repeated or already traits + {traits.Clashing.Count} left in the sidebar because another type has the id ({string.Join(", ", traits.Clashing)}); {traits.Lead} lead paragraph(s) read past");
        }

        if (result.Ranges.Any(r => r.Row.TraitDefinitions.Count > 0))
        {
            var rules = ImportPipeline.CheckRuleTraits(result.Ranges, result.Parsed);
            var keys = ImportPipeline.CheckTraitKeys(result.Parsed);
            output.WriteLine($"rule trait definitions: {rules.Read} read in {rules.Rules} rules = {rules.Taken} traits + {rules.Already} already traits + {rules.Clashing.Count} left in the rule because another type has the id ({string.Join(", ", rules.Clashing)}); " +
                $"trait keys of weapons, armor and gear: {keys.Used} used, {keys.Defined} with a trait entry, {keys.Undefined.Count} without ({string.Join(", ", keys.Undefined)})");
        }

        foreach (var cover in ImportPipeline.CheckBookmarkCoverage(spine, result.Ranges))
        {
            output.WriteLine($"bookmarks of the taken sections: {cover.Bookmarks} = {cover.Entries} entries' own + {cover.Folded} inside a taken path + {cover.LeftOut} of the sections the row leaves out; " +
                $"sidebars: {cover.TakenSidebars} taken, {cover.LeftOutSidebars} left out");
        }

        if (result.Ranges.Any(r => r.Row.Parser == "ancestries"))
        {
            var ancestries = ImportPipeline.CheckAncestryCounts(spine, blocks, result.Ranges, result.Parsed);
            output.WriteLine($"ancestries: {ancestries.Count} read, and the table of contents lists the same {ImportPipeline.CheckAncestryList(blocks, result.Parsed)}; per ancestry (lore headings, heritages, level bands, feats): " +
                string.Join("; ", ancestries.Select(a => $"{a.LoreHeadings}, {a.Heritages}, {a.Bands}, {a.Feats}")) + $"; feat headers = trait lines = level markers in each ({ancestries.Sum(a => a.FeatHeaders)} in all)");
        }

        if (result.Ranges.Any(r => r.Row.Parser == "versatile"))
        {
            var versatile = ImportPipeline.CheckVersatileCounts(spine, blocks, result.Ranges, result.Parsed);
            output.WriteLine($"versatile heritages: {versatile.Sum(v => v.Heritages)} heritages in {versatile.Count} ranges; per range (lore headings, heritages, lineage sections, level bands, feats): " +
                string.Join("; ", versatile.Select(v => $"{v.LoreHeadings}, {v.Heritages}, {v.Lineages}, {v.Bands}, {v.Feats}")) + $"; feat headers = trait lines = level markers in each ({versatile.Sum(v => v.FeatHeaders)} in all); the overview lists one kind for each range");
        }

        if (result.Ranges.Any(r => r.Row.Parser == "classes"))
        {
            var classes = ImportPipeline.CheckClassCounts(spine, blocks, result.Ranges, result.Parsed);
            output.WriteLine($"classes: {classes.Count} read; per class (flavor headings, features, subclasses, level bands, feats, feats in the printed list): " +
                string.Join("; ", classes.Select(c => $"{c.LoreHeadings}, {c.Features}, {c.Subclasses}, {c.Bands}, {c.Feats}, {c.Listed}")) + $"; feat headers = trait lines = level markers in each ({classes.Sum(c => c.FeatHeaders)} in all); the advancement table agrees with the feature rows; " +
                $"{result.GrantsByName.Resolved} feats and spells named by the classes' grants are ids, {result.GrantsByName.Left.Count} stay text ({string.Join(", ", result.GrantsByName.Left)}); {result.Curriculum.Subclasses} curriculum lines list {result.Curriculum.Names} names, each a spell of the pack");
        }

        if (ImportPipeline.CheckBackgroundCounts(blocks, result.Ranges, result.Parsed) is { } backgrounds)
        {
            output.WriteLine($"backgrounds: {backgrounds.Headers} headings = {backgrounds.BoostSentences} boost sentences = {backgrounds.FeatSentences} feat sentences = {backgrounds.Entries} entries (the chapter prints no list)");
        }

        if (ImportPipeline.CheckCompanionCounts(spine, blocks, result.Ranges, result.Parsed) is { } companions)
        {
            output.WriteLine($"companions: {companions.Bookmarks} bookmarks, {companions.Headings} headings ({(companions.Bookmarks == companions.Headings ? "agree" : "differ by the row's reason")}); {companions.CompanionHeadings} headings open a companion = {companions.SizeLines} size lines = {companions.HitPointLines} hit point lines = " +
                $"{companions.AttributeLines} attribute lines = {companions.SupportLines} support benefit lines = {companions.ManeuverLines} advanced maneuver lines = {companions.Companions} entries; {companions.Rules} rules");
        }

        if (ImportPipeline.CheckFamiliarCounts(spine, blocks, result.Ranges, result.Parsed) is { } familiars)
        {
            output.WriteLine($"familiars: {familiars.Bookmarks} bookmarks = {familiars.Headings} headings; abilities (bold names, lines of the shape, entries) by kind: " +
                string.Join("; ", familiars.Kinds.Select(k => $"{k.Key} {k.Value.Bold}, {k.Value.Shape}, {k.Value.Entries}")) + $"; {familiars.Rules} rules");
        }

        if (ImportPipeline.CheckArchetypeCounts(spine, blocks, result.Ranges, result.Parsed) is { } archetypes)
        {
            output.WriteLine($"archetypes: {archetypes.Bookmarks} bookmarks = {archetypes.Headings} headings ({archetypes.Headings - archetypes.Archetypes.Count} rules sections and {archetypes.Archetypes.Count} archetypes; {archetypes.Rules} rules in all); per archetype (feat headers, trait lines, level markers, feats): " +
                string.Join("; ", archetypes.Archetypes.Select(a => $"{a.Feats}")) + $"; feat headers = trait lines = level markers in each ({archetypes.Archetypes.Sum(a => a.Feats)} in all); one dedication feat each");
        }

        if (packDir != null)
        {
            // An imported id may not equal an id of the homebrew pack beside it (in any type): the run fails, the ids are named (they are our own invented ids or a book's item names, never a reserved word).
            var clashes = PackEmitter.HomebrewClashes(result.Final, packDir);
            if (clashes.Count > 0)
            {
                throw new DegreesException($"{clashes.Count} imported id(s) equal an id of the homebrew pack: {string.Join(", ", clashes.Take(10))}.");
            }

            output.WriteLine($"homebrew: none of the {result.Final.Count} imported ids equals one of the {PackEmitter.HomebrewIds(packDir).Count} ids of the homebrew pack");
        }

        if (result.Ranges.Any(r => r.Row.Parser == "items"))
        {
            var folds = ImportPipeline.CheckFoldCounts(spine, blocks, result.Ranges);
            output.WriteLine($"equipment: folded sections {string.Join("; ", folds.Select(f => $"{f.Children} bookmark children = {f.Headings} headings"))}");
            foreach (var c in ImportPipeline.CheckItemCounts(spine, blocks, result.Ranges, result.Parsed))
            {
                output.WriteLine($"items ({c.Kind}): {c.Tables} stat table(s), {c.TableRows} table rows, {c.Descriptions} descriptions, {c.Excluded} excluded name(s), {c.Entries} entries; {c.ArtLabels} art label(s) and {c.LeadLines} lead line(s) skipped; " +
                    string.Join(", ", c.PerCategory.Select(p => $"{p.Value} {p.Key}")));
            }
        }

        if (ImportPipeline.CheckSpellCounts(blocks, result.Ranges, result.Parsed) is { } spells)
        {
            var (degrees, heightened) = ImportPipeline.CheckSpellDegrees(blocks, result.Ranges, result.Parsed);
            var sections = ImportPipeline.CheckRuleSectionCounts(spine, blocks, result.Ranges);
            output.WriteLine($"spells: {spells.Headers} headers = {spells.TraitLines} trait lines = {spells.TraditionLines} traditions lines; the four lists name {string.Join(", ", spells.PerTradition.Select(p => $"{p.Value} {p.Key}"))} " +
                $"({spells.Listed} in all), the parsed spells say the same ({spells.Parsed}); {spells.OnNoList} on no list; {spells.ArtLabels} labels of the page's art skipped; {degrees} degree sections, {heightened} heightened entries; " +
                $"rule sections: {sections.Sum(s => s.Children)} bookmark children = {sections.Sum(s => s.Headings)} headings in {sections.Count} section(s)");
        }

        if (result.Ranges.Any(r => r.Row.Groups || r.Row.ListHeading != null))
        {
            var levels = ImportPipeline.CheckLevelCounts(blocks, result.Ranges);
            var groups = ImportPipeline.CheckEntryCounts(spine, blocks, result.Ranges.Where(r => r.Row.Groups));
            var lists = ImportPipeline.CheckRankLists(blocks, result.Ranges, result.Parsed);
            output.WriteLine($"focus spells and rituals: the level-word ranges hold (headers, trait lines, level markers) {string.Join("; ", levels.Select(l => $"{l.Headers}, {l.TraitLines}, {l.Markers}"))}; " +
                $"group headings against the section's bookmark descendants {string.Join("; ", groups.Select(g => $"{g.Headers} = {g.Bookmarks}"))}; rank list against the entries {string.Join("; ", lists.Select(l => $"{l.Listed} = {l.Entries}"))}");
        }

        if (packDir == null)
        {
            return 0;
        }

        var anyApproved = result.Final.Any(e => e.Approved);
        if (!anyApproved && !check)
        {
            throw new DegreesException("--out: no approved row has any entry, so there is nothing to write. The pack folder was not touched.");
        }

        if (check)
        {
            // With nothing approved the pack should hold no generated file at all, so every file in it is a difference.
            var differences = PackEmitter.Check(packDir, anyApproved ? files : new SortedDictionary<string, string>(StringComparer.Ordinal));
            if (differences.Count > 0)
            {
                error.WriteLine($"check failed: the pack differs from a fresh run in {differences.Count} file(s):");
                foreach (var d in differences)
                {
                    error.WriteLine("  " + d);
                }

                return 1;
            }

            output.WriteLine($"check: the pack is exactly what a fresh run writes ({files.Count} files)");
            return 0;
        }

        PackEmitter.Write(packDir, files);
        output.WriteLine($"pack: wrote {files.Count} file(s)");
        return 0;
    }

    /// <summary>
    /// The denylist step: the hashed capitalized words of everything the take-list leaves out (see <see cref="ImportPipeline.DenylistWords"/>), merged into the
    /// hash file given by <c>--out</c> (default: <c>denylist.sha256</c> in the work folder). Only counts are printed.
    /// </summary>
    private static int RunDenylist(PdfDocument doc, IReadOnlyList<SpineNode> spine, FontRoles roles, TakeList take, DegreesOptions options, TextWriter output)
    {
        var rows = take.For(options.Book).ToList();
        if (rows.Count == 0)
        {
            throw new DegreesException("The take-list has no rows for this book, so every section would count as left out.");
        }

        var layout = LayoutStage.Run(doc, roles);
        if (layout.Unclassified.Count > 0)
        {
            throw new DegreesException($"{layout.Unclassified.Sum(u => u.Letters)} letters have no font role; run the default command to see where.");
        }

        var blocks = BlocksStage.Run(layout.Pages, ImportPipeline.OptionsFor(spine, rows));
        var ranges = TakeStage.Resolve(spine, blocks, rows);
        var planned = TakeStage.PlannedRanges(spine, blocks, options.Book, take.Planned);
        var redactions = RedactionTable.Embedded();
        var stable = StableIds(options.Pack);
        var redacted = ImportPipeline.RedactedWords(blocks, ranges, redactions, options.Book, spine, stable, options.Pack);
        var redactedPairs = ImportPipeline.RedactedPairs(blocks, ranges, redactions, options.Book, spine, stable);
        // The names this book's run ships (the approved entries, after the redaction rows renamed some) are left off the word and pair lists, as the titles are; a reserved name stays (ImportPipeline.ShippedNameTerms).
        // A monster book run resolves its creatures against the player book's pack, as `run` does.
        var otherPack = options.Book == "mc" ? ImportPipeline.ReadOtherPack(options.Pack != null && Directory.Exists(Path.Combine(Path.GetFullPath(options.Pack), "..", "rules-core")) ? Path.Combine(Path.GetFullPath(options.Pack), "..", "rules-core") : PackEmitter.CommittedPackDir()) : null;
        var run = ImportPipeline.Run(blocks, spine, rows, redactions, options.Book, stable, otherPack: otherPack);
        // Only entry names count as shipped names: a creature's ability names passed no name gate, so they may not certify their own words (a coined term there stays on the lists).
        var shippedNames = run.Final.Where(e => e.Approved).Select(e => e.Name).ToList();
        // The creature text the run reads and then drops (setting descriptions, dropped creatures) is left-out text for both lists: the setting's names live there.
        var dropped = run.DroppedText;
        var (shippedWords, shippedPairs) = ImportPipeline.ShippedNameTerms(shippedNames, redacted.Names, Waivers.EmbeddedCompounds(), withForms: options.Book != "pc",
            // A later book's shipped name keeps its pairs off the list unless a word of the pair is still reserved there (an ordinary word of a dropped name the book writes in lowercase often is not).
            reservedForms: options.Book != "pc" ? ImportPipeline.ReservedForms(redacted.Names, ImportPipeline.EarlierPackWords(options.Pack), ImportPipeline.CommonWords(blocks).ToHashSet(StringComparer.Ordinal)) : null);
        var (words, excluded) = ImportPipeline.DenylistWords(blocks, ranges, Waivers.Embedded(), 3, planned, redacted, options.Pack, shippedWords, dropped);
        var path = options.Out ?? Path.Combine(options.Work, Denylist.FileName("denylist", options.Book));
        if (options.Out == null)
        {
            PathGuard.EnsureOutsideGitTree(options.Work, "--work");
            Directory.CreateDirectory(options.Work);
        }

        // A waiver lifts a hash only when this book's own left-out text would hash the word without it, and never a reserved name (see ImportPipeline.LiftedWaivers).
        var withoutWaivers = ImportPipeline.DenylistWords(blocks, ranges, new HashSet<string>(StringComparer.Ordinal), 3, planned, redacted, options.Pack, droppedText: dropped).Words;
        var liftedWords = ImportPipeline.LiftedWaivers(Waivers.Embedded(), redacted.Names, withoutWaivers);
        var liftedPairs = ImportPipeline.LiftedPairWaivers(Waivers.Embedded(), ImportPipeline.DenylistPairs(blocks, ranges, planned, words, new HashSet<string>(StringComparer.Ordinal), redactedPairs, packDir: options.Pack, droppedText: dropped));
        var phraseHashes = ImportPipeline.RedactedPhrases(blocks, ranges, redactions, options.Book, spine, stable).Select(Denylist.PhraseHash)
            // The multi-word names a row takes out of a sentence are listed on the row as hashes (never words).
            .Concat(redactions.Rows.Where(r => r.Book == null || r.Book == options.Book).SelectMany(r => r.Phrases))
            .Distinct(StringComparer.Ordinal).OrderBy(h => h, StringComparer.Ordinal).ToList();
        var pairs = ImportPipeline.DenylistPairs(blocks, ranges, planned, words, Waivers.Embedded(), redactedPairs, shippedPairs, options.Pack, dropped);
        var common = ImportPipeline.CommonWords(blocks);
        var openers = ImportPipeline.OpenerWords(blocks, ranges);
        var hashes = new BookHashes(options.Book)
        {
            Words = words.Select(Denylist.Hash).ToList(),
            LiftedWords = liftedWords,
            NeverDropped = ImportPipeline.NeverDropped(redacted, ImportPipeline.DenylistExclusions(blocks, ranges, Waivers.Embedded(), 3, shippedWords), options.Pack,
                // The common-word filter on reserved names is a later book's rule (as in DenylistWords); the player book keeps every removed name reserved.
                options.Book != "pc" ? ImportPipeline.CommonWords(blocks).ToHashSet(StringComparer.Ordinal) : null),
            Pairs = pairs,
            LiftedPairs = liftedPairs,
            // A fresh review counts a gone pair as waived when a named pair waiver hashes to it, whether or not the left-out text still makes it (a pair that a taken range has since said is no longer made, and a person has named it).
            NamedPairs = liftedPairs.Concat(Waivers.Embedded().Where(w => w.Contains(' ')).Select(Denylist.Hash)).Distinct(StringComparer.Ordinal).ToList(),
            ExplainedPairs = ImportPipeline.ExplainedPairs(blocks, ranges, planned, words, shippedPairs, options.Pack, dropped),
            RetiredPairs = Waivers.EmbeddedRetired(),
            Common = Denylist.Format(common.Concat(openers).Concat(Waivers.Embedded())).Split('\n', StringSplitOptions.RemoveEmptyEntries),
            Phrases = phraseHashes,
            Shipped = shippedWords.Select(Denylist.Hash).Concat(shippedPairs.Select(p => Denylist.PairHash(p.First, p.Second))).ToHashSet(StringComparer.Ordinal),
        };

        // A reviewer's aid in the work folder only: the words of this list that a generated pack of the system already says (each is a game term to waive, a row to fix or a drop to reconsider).
        var packsRoot = Path.GetDirectoryName(PackEmitter.CommittedPackDir());
        if (packsRoot != null && Directory.Exists(packsRoot))
        {
            PathGuard.EnsureOutsideGitTree(options.Work, "--work");
            Directory.CreateDirectory(options.Work);
            var said = Directory.GetFiles(packsRoot, "*.yaml", SearchOption.AllDirectories).Where(f => Path.GetFileName(f) is not ("manifest.yaml" or PackEmitter.ReportFile))
                .SelectMany(f => PackWordCheck.Words(File.ReadAllText(f))).Select(w => w.ToLowerInvariant()).ToHashSet(StringComparer.Ordinal);
            WriteText(options.Work, "denylist-pack-words.txt", string.Concat(words.Where(said.Contains).Select(w => w + "\n")));

            // And the words and pairs of words the packs say that the committed lists of every book (as this build embeds them) hold, by file.
            var deny = Denylist.Embedded();
            var denyPairs = Denylist.EmbeddedPairs();
            var hits = new List<string>();
            // Which committed file (beside the list this run writes) holds each hit, so a reviewer knows whose list it is.
            var dataFolder = Path.GetDirectoryName(Path.GetFullPath(path))!;
            var byFile = Directory.GetFiles(dataFolder, "degrees-*.sha256").Where(f => Path.GetFileName(f).StartsWith("degrees-denylist", StringComparison.Ordinal) || Path.GetFileName(f).StartsWith("degrees-pairs", StringComparison.Ordinal)
                    // The common lists too: a hit whose book writes it in lowercase often passes the kind test.
                    || Path.GetFileName(f).StartsWith("degrees-common", StringComparison.Ordinal))
                .OrderBy(f => f, StringComparer.Ordinal).Select(f => (Name: Path.GetFileName(f), Hashes: ReadHashes(f))).ToList();
            string Holders(string hash) => string.Join(",", byFile.Where(f => f.Hashes.Contains(hash)).Select(f => f.Name));
            foreach (var file in Directory.GetFiles(packsRoot, "*.yaml", SearchOption.AllDirectories).Where(f => Path.GetFileName(f) is not ("manifest.yaml" or PackEmitter.ReportFile)).OrderBy(f => f, StringComparer.Ordinal))
            {
                var fileWords = PackWordCheck.Words(File.ReadAllText(file)).Select(w => w.ToLowerInvariant()).ToList();
                var name = Path.GetRelativePath(packsRoot, file);
                hits.AddRange(fileWords.Distinct().Where(w => deny.Contains(Denylist.Hash(w))).Select(w => $"{name} | word | {w} | {Holders(Denylist.Hash(w))} | {Denylist.Hash(w)[..8]}"));
                hits.AddRange(PackWordCheck.CapitalPairs(File.ReadAllText(file)).Distinct().Where(p => denyPairs.Contains(Denylist.PairHash(p.First, p.Second)))
                    .Select(p => $"{name} | pair | {p.First} {p.Second} | {Holders(Denylist.PairHash(p.First, p.Second))} | {Denylist.PairHash(p.First, p.Second)[..8]}"));
            }

            WriteText(options.Work, "denylist-pack-hits.txt", string.Concat(hits.Select(h => h + "\n")));
        }

        if (options.Fresh)
        {
            // The reviewer sees, by hash only, which pairs a fresh run drops because an earlier book's pack says them (that book's own files still gate them).
            var earlierPairs = ImportPipeline.EarlierPackPairs(options.Pack).Select(p => Denylist.PairHash(p.First, p.Second)).ToHashSet(StringComparer.Ordinal);
            var next = pairs.ToHashSet(StringComparer.Ordinal);
            var goneEarlier = ReadHashes(HashFilePaths(path, options.Book).Pairs).Where(h => !next.Contains(h) && earlierPairs.Contains(h)).OrderBy(h => h, StringComparer.Ordinal).ToList();
            output.WriteLine($"fresh pairs: {goneEarlier.Count} pair(s) an earlier book's pack says would be dropped ({string.Join(", ", goneEarlier.Select(h => h[..8]))})");

            // A reviewer's aid in the work folder only: each gone pair that nothing explains, with the places the book writes it (whether those lines are left out, and in a row's redacted pairs).
            var unexplained = ReadHashes(HashFilePaths(path, options.Book).Pairs).Where(h => !next.Contains(h) && !hashes.ExplainedPairs.Contains(h) && !hashes.NamedPairs.Contains(h)).ToHashSet(StringComparer.Ordinal);
            if (unexplained.Count > 0)
            {
                PathGuard.EnsureOutsideGitTree(options.Work, "--work");
                Directory.CreateDirectory(options.Work);
                var leftOutLines = ImportPipeline.LeftOutLines(blocks, ranges, planned).ToHashSet(StringComparer.Ordinal);
                var rowPairs = redactedPairs.Select(p => Denylist.PairHash(p.First, p.Second)).ToHashSet(StringComparer.Ordinal);
                var found = blocks.Blocks.SelectMany(b => b.Lines.Select(l => (b.Page, Line: l)))
                    .SelectMany(x => PackWordCheck.CapitalPairs(x.Line).Select(p => (x.Page, x.Line, Hash: Denylist.PairHash(p.First, p.Second), Pair: p.First + " " + p.Second)))
                    .Where(x => unexplained.Contains(x.Hash))
                    .Select(x => $"{x.Hash[..8]} | {x.Pair} | page {x.Page} | left out: {leftOutLines.Contains(x.Line)} | row pair: {rowPairs.Contains(x.Hash)} | {x.Line}\n");
                WriteText(options.Work, "fresh-unexplained-pairs.txt", string.Concat(found) + string.Concat(unexplained.Select(h => $"{h[..8]} | row pair: {rowPairs.Contains(h)}\n")));
                output.WriteLine($"fresh pairs: {unexplained.Count} pair(s) nothing explains; see fresh-unexplained-pairs.txt in {options.Work}");
            }
        }

        var totals = WriteBookHashes(path, hashes, options.Fresh, output);
        string Added(int total, int before) => options.Fresh ? string.Empty : $" ({total - before} new)";
        output.WriteLine($"denylist: {words.Count} word(s) hashed from the sections left out ({planned.Count} planned section(s) are not left out), {excluded} common, waived, book-key or shipped-name word(s) left off " +
            $"({shippedWords.Count} word(s) and {shippedPairs.Count} pair(s) of the {shippedNames.Count} shipped names); the file now holds {totals.Words} hash(es){Added(totals.Words, totals.WordsBefore)}");
        output.WriteLine($"pairs: {pairs.Count} pair(s) of capitalized words hashed from the sections left out; the file now holds {totals.Pairs} hash(es){Added(totals.Pairs, totals.PairsBefore)}");
        output.WriteLine($"common words: {common.Count} lowercase word(s) and {openers.Count} sentence-opener word(s) of this book hashed; the file now holds {totals.Common} hash(es){Added(totals.Common, totals.CommonBefore)}");
        output.WriteLine($"phrases: {phraseHashes.Count} name(s) of more than one word removed by a row hashed; the file now holds {totals.Phrases} hash(es){Added(totals.Phrases, totals.PhrasesBefore)}");
        return 0;
    }

    /// <summary>What one book's denylist run made, all as hashes, for <see cref="WriteBookHashes"/>.</summary>
    public sealed record BookHashes(string Book)
    {
        public IReadOnlyList<string> Words { get; init; } = Array.Empty<string>();
        public IReadOnlyList<string> LiftedWords { get; init; } = Array.Empty<string>();
        public IReadOnlySet<string> NeverDropped { get; init; } = new HashSet<string>(StringComparer.Ordinal);
        public IReadOnlyList<string> Pairs { get; init; } = Array.Empty<string>();
        public IReadOnlyList<string> LiftedPairs { get; init; } = Array.Empty<string>();
        public IReadOnlyList<string> NamedPairs { get; init; } = Array.Empty<string>();
        public IReadOnlySet<string> ExplainedPairs { get; init; } = new HashSet<string>(StringComparer.Ordinal);
        public IReadOnlyDictionary<string, string>? RetiredPairs { get; init; }
        public IReadOnlyList<string> Common { get; init; } = Array.Empty<string>();
        public IReadOnlyList<string> Phrases { get; init; } = Array.Empty<string>();

        /// <summary>The hashes of the words and pairs of the names the run ships, so the fresh review counts how many it removes for that reason.</summary>
        public IReadOnlySet<string> Shipped { get; init; } = new HashSet<string>(StringComparer.Ordinal);
    }

    /// <summary>How many hashes each of the book's four files holds after the write, and held before it.</summary>
    public sealed record BookHashTotals(int Words, int WordsBefore, int Pairs, int PairsBefore, int Common, int CommonBefore, int Phrases, int PhrasesBefore);

    /// <summary>The four hash file paths of a book, beside the denylist file <paramref name="denylistPath"/> (see <see cref="Denylist.FileName"/>).</summary>
    public static (string Denylist, string Pairs, string Common, string Phrases) HashFilePaths(string denylistPath, string book)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(denylistPath))!;
        return (denylistPath, Path.Combine(folder, Denylist.FileName("pairs", book)), Path.Combine(folder, Denylist.FileName("common", book)), Path.Combine(folder, Denylist.FileName("phrases", book)));
    }

    /// <summary>
    /// Writes one book's four hash files: the denylist at <paramref name="denylistPath"/> and its pairs, common and phrases files beside it, under the book's names. No other book's file is read or written, so
    /// <c>--fresh</c> for one book leaves every other book's files as they are, whatever rows the take-list has. <paramref name="denylistPath"/> may not be a hash file name of another book or kind. With
    /// <paramref name="fresh"/> the run is reviewed before anything is written (it never drops a hash of a dropped entry's name or of a redacted word that is not waived, common, a title word or a shipped name word,
    /// never drops a pair a waiver, a title, a shipped name or a denied word does not explain), and the files hold this run's hashes alone; otherwise they are merged into what the files hold.
    /// </summary>
    public static BookHashTotals WriteBookHashes(string denylistPath, BookHashes hashes, bool fresh, TextWriter output)
    {
        var name = Path.GetFileName(denylistPath);
        var own = Denylist.FileName("denylist", hashes.Book);
        if (name != own && Denylist.Kinds.Any(k => DegreesOptions.Books.Any(b => Denylist.FileName(k, b) == name)))
        {
            throw new DegreesException($"--out names another book's or another kind's hash file; book {hashes.Book} writes its denylist to {own}.");
        }

        var (path, pairsFile, commonFile, phrasesFile) = HashFilePaths(denylistPath, hashes.Book);
        if (fresh)
        {
            var empty = new HashSet<string>(StringComparer.Ordinal);
            var reviews = new[]
            {
                ImportPipeline.ReviewFresh("denylist", ReadHashes(path), hashes.Words, hashes.LiftedWords, hashes.NeverDropped, null, shipped: hashes.Shipped),
                ImportPipeline.ReviewFresh("pairs", ReadHashes(pairsFile), hashes.Pairs, hashes.NamedPairs, empty, hashes.ExplainedPairs, hashes.RetiredPairs, hashes.Shipped),
                ImportPipeline.ReviewFresh("common", ReadHashes(commonFile), hashes.Common, Array.Empty<string>(), empty, null),
                // A removed name's phrase is never dropped: the list only grows with the rows.
                ImportPipeline.ReviewFresh("phrases", ReadHashes(phrasesFile), hashes.Phrases, Array.Empty<string>(), ReadHashes(phrasesFile), null),
            };
            foreach (var r in reviews)
            {
                foreach (var gone in r.Retired ?? Array.Empty<string>())
                {
                    output.WriteLine($"fresh {r.File}: drops the retired pair {gone}");
                }

                output.WriteLine($"fresh {r.File}: writes {r.Written} (kept {r.Kept}, new {r.New}); removes {r.Waived + r.Taken + r.Titles}: {r.Waived} waived, {r.Taken} of left-out text since taken or common, {r.Titles} pair(s) of a title, a shipped name or a denied word; " +
                    $"{r.Shipped} of the removed are a word or pair of a shipped name");
            }
        }

        string Lines(IEnumerable<string> list) => string.Concat(list.Select(h => h + "\n"));
        var wordsBefore = MergeDenylist(path, Lines(hashes.Words), out var words, lifted: hashes.LiftedWords, fresh: fresh);
        // The pairs of capitalized words go beside it too: a name of two words that each pass the word gates (see ImportPipeline.DenylistPairs).
        var pairsBefore = MergeDenylist(pairsFile, Lines(hashes.Pairs), out var pairs, PairsHeader, hashes.LiftedPairs, fresh);
        // The book's common lowercase words go beside it, as hashes too: the allowlist gate lets an ordinary word open a sentence.
        var commonBefore = MergeDenylist(commonFile, Lines(hashes.Common), out var common, CommonHeader, fresh: fresh);
        // The phrases of the names that the redaction rows remove (more than one word): the whole name, so a name of ordinary words is caught as a name.
        var phrasesBefore = MergeDenylist(phrasesFile, Lines(hashes.Phrases), out var phrases, PhrasesHeader, fresh: fresh);
        return new BookHashTotals(words, wordsBefore, pairs, pairsBefore, common, commonBefore, phrases, phrasesBefore);
    }

    /// <summary>The hashes a hash file holds (its comment lines and blank lines left out); none when the file is not there.</summary>
    public static HashSet<string> ReadHashes(string path) => File.Exists(path)
        ? File.ReadAllLines(path).Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith('#')).ToHashSet(StringComparer.Ordinal)
        : new HashSet<string>(StringComparer.Ordinal);

    /// <summary>The shipped ids a run reads: those of the pack folder it names, else those of the committed rules pack (null when neither is found; the entries then keep shipping order).</summary>
    public static IReadOnlyDictionary<string, string>? StableIds(string? packDir)
    {
        var dir = packDir ?? PackEmitter.CommittedPackDir();
        return dir == null ? null : PackEmitter.ShippedIds(dir);
    }

    private const string PhrasesHeader =
        "# The hashed phrases of the local book importer: one lowercase hex SHA-256 of a whole name of more than one word that a redaction row removes, lowercased, with single spaces, no words.\n" +
        "# The denylist test fails a pack that says a run of words that hashes to one of these. `degrees denylist --fresh` never drops one.\n";

    private const string PairsHeader =
        "# The hashed pairs of the local book importer: one lowercase hex SHA-256 of two lowercased words with a space between, no words.\n" +
        "# A pair is two capitalized words that follow one another in the text the take-list leaves out, where neither word is on the word denylist and the pair is not game text.\n" +
        "# The denylist test fails a pack that says one: it catches a name of two words that each pass the word gates alone.\n";

    private const string CommonHeader =
        "# The hashed common words of the local book importer: one lowercase hex SHA-256 of a lowercased word per line, no words.\n" +
        "# A word is here when the book writes it in lowercase at least three times, or capitalizes it at the start of a sentence and nowhere else but also writes it in lowercase,\n" +
        "# or when a person reviewed it as an ordinary word (the waiver file).\n" +
        "# The allowlist gate lets such a word open a sentence, unless it is on the denylist. Only the first kind is left off the denylist.\n";

    /// <summary>
    /// Writes the union of the hashes already in <paramref name="path"/> and <paramref name="hashes"/>, under the file's own comment header, less the hashes in <paramref name="lifted"/>
    /// (the words and pairs a person has reviewed and waived: the file may not hold them, and a waiver written after the hash was committed lifts it here). Returns how many were there before.
    /// </summary>
    public static int MergeDenylist(string path, string hashes, out int total, string? defaultHeader = null, IEnumerable<string>? lifted = null, bool fresh = false)
    {
        var drop = (lifted ?? Array.Empty<string>()).ToHashSet(StringComparer.Ordinal);
        var DefaultHeader = defaultHeader ?? "# The hashed denylist of the local book importer: one lowercase hex SHA-256 of a lowercased word per line, no names.\n";
        var header = new StringBuilder();
        var existing = new List<string>();
        if (File.Exists(path))
        {
            foreach (var line in File.ReadAllText(path).Split('\n'))
            {
                if (line.StartsWith('#'))
                {
                    header.Append(line).Append('\n');
                }
                else if (line.Trim().Length > 0)
                {
                    if (!System.Text.RegularExpressions.Regex.IsMatch(line.Trim(), "^[0-9a-f]{64}$"))
                    {
                        throw new DegreesException("--out names a file that is not a hash list (a line is not a SHA-256 hash); nothing was written.");
                    }

                    if (!fresh)
                    {
                        existing.Add(line.Trim());
                    }
                }
            }
        }

        var all = existing.Concat(hashes.Split('\n', StringSplitOptions.RemoveEmptyEntries)).Distinct(StringComparer.Ordinal).Where(h => !drop.Contains(h)).OrderBy(h => h, StringComparer.Ordinal).ToList();
        File.WriteAllText(path, (header.Length > 0 ? header.ToString() : DefaultHeader) + string.Concat(all.Select(h => h + "\n")), new UTF8Encoding(false));
        total = all.Count;
        return existing.Distinct(StringComparer.Ordinal).Count();
    }

    private static bool CheckFingerprint(PdfDocument doc, IReadOnlyList<SpineNode> spine, BookFingerprint book, TextWriter output)
    {
        var counts = SpineStage.CountsByDepth(spine);
        var ok = doc.NumberOfPages == book.Pages && counts.SequenceEqual(book.Bookmarks);
        output.WriteLine($"fingerprint: {doc.NumberOfPages} pages, bookmarks per depth [{string.Join(", ", counts)}]; " + (ok ? "matches printing " + book.Printing : "does not match"));
        return ok;
    }

    private static int ReportNotice(NoticeResult result, TextWriter output, TextWriter error)
    {
        (result.Ok ? output : error).WriteLine(result.Message);
        return result.Ok ? 0 : 1;
    }

    /// <summary>Writes one output file after guarding its real path. A file already there is deleted first, so a planted link is replaced, not followed.</summary>
    private static void Write<T>(string folder, string name, T value) => WriteText(folder, name, JsonSerializer.Serialize(value, JsonOptions));

    private static void WriteText(string folder, string name, string text)
    {
        var path = Path.Combine(folder, name);
        PathGuard.EnsureOutsideGitTree(path, "An output file");
        File.Delete(path);
        File.WriteAllText(path, text);
    }
}
