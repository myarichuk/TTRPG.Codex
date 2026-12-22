using Codex.ContentImport.Pdf;

namespace Codex.ContentImport.Degrees;

/// <summary>One definition a glossary-style sidebar holds: its name, whether the row makes it a rule, and its parts (the paragraphs the reader found).</summary>
public sealed record SidebarDefinition(string Name, bool AsRule, List<LabelledText> Parts);

/// <summary>A rule of a row whose labelled paragraphs define traits (<see cref="TakeRow.TraitDefinitions"/>): its bookmark path as the row names it, and the paragraph (a heading, as the book prints it) after which the definitions start.</summary>
public sealed class TraitDefinitionsOf
{
    public List<string> Path { get; set; } = new();

    public string? After { get; set; }

    /// <summary>Terms the rule prints that are no trait of the pack: a definition that says only who uses the weapon, with no mechanic in it. A name that is not among the definitions fails the run.</summary>
    public List<string> Skip { get; set; } = new();
}

/// <summary>A term one box words in its own way (<see cref="TakeRow.SidebarVariants"/>): the box's path, the term as the box prints it, and the name of the rule that holds its wording.</summary>
public sealed class SidebarVariant
{
    public List<string> Path { get; set; } = new();

    public string Term { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;
}

/// <summary>What a row's sidebar of definitions read as: the definitions, and the lead paragraphs read past (a sentence that says what the box is).</summary>
public sealed record SidebarScan(List<SidebarDefinition> Definitions, int Lead);

public static partial class EntriesStage
{
    /// <summary>A paragraph that opens with a short bold term and a colon: <c>Stance: text</c>. The term is up to three words, the first capitalized.</summary>
    [System.Text.RegularExpressions.GeneratedRegex(@"^(?<name>[A-Z][A-Za-z'’-]*(?: [A-Za-z'’-]+){0,2}): (?<text>\S.*)$", System.Text.RegularExpressions.RegexOptions.Singleline)]
    private static partial System.Text.RegularExpressions.Regex TermAndText();

    /// <summary>
    /// Reads the blocks of one taken sidebar into definitions. A heading in the block-header font (other than the sidebar's own title) opens a definition named by it, whose text is what follows up to the next heading;
    /// before the first heading, a paragraph that opens with a bold term and a colon opens one, and its next paragraphs go on with it. Text before the first definition is the lead, read past and counted.
    /// </summary>
    public static SidebarScan ScanSidebarDefinitions(TakeRow row, List<Block> taken, string title, HashSet<string> compounds)
    {
        var key = BlocksStage.SidebarTitleSet.Key(title);
        bool PartOfTitle(Block block)
        {
            var headingKey = BlocksStage.SidebarTitleSet.Key(string.Join(' ', block.Lines));
            return block.Role == "block-header" && headingKey.Length >= 4 && key.Length > headingKey.Length && (key.StartsWith(headingKey, StringComparison.Ordinal) || key.EndsWith(headingKey, StringComparison.Ordinal));
        }

        var acrossGutter = taken.Where(PartOfTitle).Select(b => b.Column).Distinct().Count() > 1;
        if (acrossGutter)
        {
            taken = JoinAcrossGutter(taken);
        }

        var asBody = row.BodySidebars.Any(s => SpinePaths.SegmentIs(s, title));
        var groups = new List<(string? Heading, List<Block> Blocks)> { (null, new List<Block>()) };
        foreach (var block in taken)
        {
            var headingKey = BlocksStage.SidebarTitleSet.Key(string.Join(' ', block.Lines));
            if (block.Role == "block-header")
            {
                if (headingKey == key || (acrossGutter && PartOfTitle(block)))
                {
                    continue;
                }

                groups.Add((Clean(string.Join(' ', block.Lines)), new List<Block>()));
                continue;
            }

            groups[^1].Blocks.Add(block);
        }

        var definitions = new List<SidebarDefinition>();
        var lead = 0;
        foreach (var (heading, blocks) in groups)
        {
            var scratch = new ParsedEntry();
            var reader = new BodyReader(scratch, compounds, false, row.TableRows, null, row.Subheadings || asBody, row.ProseBoxes) { LowerContinues = asBody, ListEndsAtStop = asBody };
            foreach (var block in blocks)
            {
                reader.Read(asBody && block.Role == "body" ? block : block with { Role = "rules" });
            }

            reader.Finish();
            if (heading != null)
            {
                if (scratch.Parts.Count == 0)
                {
                    throw new DegreesException($"Chapter {row.Chapter}: the heading of a definition in a sidebar has no text under it.");
                }

                definitions.Add(new SidebarDefinition(heading, row.SidebarRules.Contains(heading, StringComparer.OrdinalIgnoreCase), scratch.Parts));
                continue;
            }

            var terms = SplitTerms(scratch.Parts, row.SidebarRules);
            definitions.AddRange(terms.Definitions);
            lead += terms.Lead;
        }

        return new SidebarScan(definitions, lead);
    }

    /// <summary>Cuts paragraphs into definitions: a paragraph that opens with a bold term and a colon opens one, and the paragraphs after it go on with it. Paragraphs before the first are the lead.</summary>
    private static SidebarScan SplitTerms(IEnumerable<LabelledText> parts, IReadOnlyCollection<string> rules)
    {
        var definitions = new List<SidebarDefinition>();
        var lead = 0;
        foreach (var part in parts)
        {
            var m = part.Label.Length == 0 ? TermAndText().Match(part.Text) : null;
            if (m is { Success: true })
            {
                var name = m.Groups["name"].Value;
                definitions.Add(new SidebarDefinition(name, rules.Contains(name, StringComparer.OrdinalIgnoreCase), new List<LabelledText> { new(string.Empty, m.Groups["text"].Value) }));
            }
            else if (definitions.Count > 0)
            {
                definitions[^1].Parts.Add(part);
            }
            else
            {
                lead++;
            }
        }

        return new SidebarScan(definitions, lead);
    }

    /// <summary>
    /// The trait definitions inside a rule (<see cref="TakeRow.TraitDefinitions"/>): the labelled paragraphs of the rule's text, after the paragraph named by <see cref="TraitDefinitionsOf.After"/> when the row names one. The
    /// rule is left as it is. A definition whose id another trait has already is skipped; the run counts them (<see cref="ImportPipeline.CheckRuleTraits"/>).
    /// </summary>
    internal static SidebarScan ScanRuleDefinitions(ParsedEntry rule, TraitDefinitionsOf spec)
    {
        var parts = rule.Parts.AsEnumerable();
        if (spec.After != null)
        {
            var at = rule.Parts.FindIndex(p => p.Label.Length == 0 && p.Text.Equals(spec.After, StringComparison.OrdinalIgnoreCase));
            if (at < 0)
            {
                throw new DegreesException($"Rule {rule.Name}: the paragraph '{spec.After}', after which its trait definitions start, is not in it.");
            }

            parts = rule.Parts.Skip(at + 1);
        }

        var scan = SplitTerms(parts, Array.Empty<string>());
        foreach (var skipped in spec.Skip)
        {
            if (scan.Definitions.RemoveAll(d => d.Name.Equals(skipped, StringComparison.OrdinalIgnoreCase)) == 0)
            {
                throw new DegreesException($"Rule {rule.Name}: the term '{skipped}' the row skips is not among the rule's trait definitions.");
            }
        }

        return scan;
    }

    private static List<ParsedEntry> TraitsOfRule(TakenRange range, ParsedEntry rule, string book, HashSet<string> compounds, List<ParsedEntry> earlier)
    {
        var result = new List<ParsedEntry>();
        var spec = range.Row.TraitDefinitions.FirstOrDefault(t => t.Path.SequenceEqual(range.Row.PathOf(range), StringComparer.OrdinalIgnoreCase));
        if (spec == null)
        {
            return result;
        }

        foreach (var definition in ScanRuleDefinitions(rule, spec).Definitions)
        {
            var entry = NewEntry(range, book, Clean(definition.Name), compounds, "trait", "traits", null);
            entry.FromDefinition = true;
            foreach (var part in definition.Parts)
            {
                entry.Parts.Add(part);
                entry.Paragraphs.Add(ParsedEntry.RenderParts(new[] { part }));
            }

            if (earlier.Concat(result).Any(e => e.Id == entry.Id && e.Type == "trait"))
            {
                continue;
            }

            result.Add(entry);
        }

        return result;
    }

    /// <summary>
    /// A sidebar whose title is set across the gutter has its opening line set across it too: the line's last words are a block of their own at the top of the next column, level with the line's first block. That block
    /// goes on the end of the first one, so the words are not read after the text of the first column.
    /// </summary>
    private static List<Block> JoinAcrossGutter(List<Block> taken)
    {
        const double Level = 1;
        var result = new List<Block>();
        foreach (var block in taken)
        {
            var left = block.Role == "body" && block.Lines.Count == 1
                ? result.FindIndex(b => b.Role == "body" && b.Page == block.Page && b.Column < block.Column && b.Lines.Count == 1 && Math.Abs(b.Top - block.Top) <= Level && Math.Abs(b.Bottom - block.Bottom) <= Level)
                : -1;
            if (left < 0)
            {
                result.Add(block);
                continue;
            }

            var first = result[left];
            result[left] = first with
            {
                Lines = first.Lines.Concat(block.Lines).ToList(),
                Right = block.Right,
                Info = first.Info != null && block.Info != null ? first.Info.Concat(block.Info).ToList() : null,
            };
        }

        return result;
    }

    /// <summary>
    /// The sidebars a rules row takes as glossaries (<see cref="TakeRow.SidebarTraits"/>): a <c>trait</c> entry for each definition (or a <c>rule</c> when the row says so). A definition whose id an earlier
    /// entry of the same type has is not made twice: the glossary's trait of that name stays the one trait (it is skipped), and the same definition in another class's box is read once (the first stays). Two
    /// different definitions of one name are a mistake and fail the run, so a reviewer decides which is meant.
    /// </summary>
    private static List<ParsedEntry> ParseSidebarTraits(TakenRange range, BlocksResult blocks, IReadOnlyList<SpineNode> spine, string book, HashSet<string> compounds, List<ParsedEntry> earlier)
    {
        var result = new List<ParsedEntry>();
        foreach (var path in range.Row.SidebarTraits)
        {
            var (node, title) = ImportPipeline.ResolveSidebar(spine, path) ?? throw new DegreesException($"Chapter {range.Row.Chapter}: a sidebar path of the row must be one sidebar of the book.");
            title = title.TrimStart('=');
            var taken = FindTakenSidebar(blocks, node, title) ?? throw new DegreesException($"Chapter {range.Row.Chapter}: the sidebar the row takes ({title}) was not found among the page's blocks.");
            foreach (var definition in ScanSidebarDefinitions(range.Row, taken, title, compounds).Definitions)
            {
                var asRule = definition.AsRule;
                // A term a class words in its own way is declared by the row (sidebarVariants): it is a rule of its own name, so the one trait of that key keeps one wording.
                var variant = range.Row.SidebarVariants.FirstOrDefault(v => v.Term.Equals(definition.Name, StringComparison.OrdinalIgnoreCase) && v.Path.SequenceEqual(path, StringComparer.OrdinalIgnoreCase));
                var entry = variant != null
                    ? NewEntry(range, book, variant.Name, compounds, "rule", "rules", range.Row.Category)
                    : NewEntry(range, book, definition.Name, compounds, asRule ? "rule" : "trait", asRule ? "rules" : "traits", asRule ? range.Row.Category : null);
                if (variant != null)
                {
                    // A variant is for words that differ: one that says the same words as the trait is a needless rule, and a variant with no trait to differ from has nothing to vary.
                    var trait = earlier.Concat(result).FirstOrDefault(e => e.Type == "trait" && e.Id == Slug(definition.Name) && e.FromDefinition)
                        ?? throw new DegreesException($"Chapter {range.Row.Chapter}: the variant '{variant.Name}' of the term '{definition.Name}' has no earlier trait of that term to differ from.");
                    var same = new ParsedEntry();
                    foreach (var part in definition.Parts)
                    {
                        same.Paragraphs.Add(ParsedEntry.RenderParts(new[] { part }));
                    }

                    if (SameWords(trait, same))
                    {
                        throw new DegreesException($"Chapter {range.Row.Chapter}: the variant '{variant.Name}' says the same words as the trait '{definition.Name}'; take the variant out of the row.");
                    }
                }

                asRule |= variant != null;
                entry.Source = SpanText.Normalize(book + " > " + string.Join(" > ", path.Select(s => SpinePaths.IsHashSegment(s) ? "Sidebar" : s)));
                entry.FromDefinition = !asRule;
                foreach (var part in definition.Parts)
                {
                    entry.Parts.Add(part);
                    entry.Paragraphs.Add(ParsedEntry.RenderParts(new[] { part }));
                }

                // A trait defined before stays the one trait. The same words in another class's box are read once (counted); other words are a mistake, which the row must declare (sidebarVariants).
                var before = entry.Type == "trait" ? earlier.Concat(result).FirstOrDefault(e => e.Id == entry.Id && e.Type == "trait") : null;
                if (before != null)
                {
                    if (before.FromDefinition && before.Source != entry.Source && !SameWords(before, entry))
                    {
                        throw new DegreesException($"Chapter {range.Row.Chapter}: the term '{definition.Name}' of '{entry.Source}' is worded differently from the trait of the same name made from '{before.Source}'; declare it in the row's sidebarVariants (a rule of its own name) or take one box out.");
                    }

                    continue;
                }

                result.Add(entry);
            }
        }

        return result;
    }

    /// <summary>Whether two entries say the same words: the paragraphs, with the spaces collapsed and the case ignored.</summary>
    internal static bool SameWords(ParsedEntry a, ParsedEntry b)
    {
        static string Words(ParsedEntry e) => SpanText.Normalize(string.Join("\n", e.Paragraphs)).ToLowerInvariant();
        return Words(a) == Words(b);
    }

    /// <summary>The blocks of a taken sidebar: kept under its title's key, and its page when more than one taken bookmark has that title (see <see cref="BlocksOptions.PagedSidebarKeys"/>).</summary>
    internal static List<Block>? FindTakenSidebar(BlocksResult blocks, SpineNode node, string title)
    {
        var key = BlocksStage.SidebarTitleSet.Key(title);
        if (blocks.TakenSidebars == null)
        {
            return null;
        }

        if (blocks.TakenSidebars.TryGetValue(key + "@" + node.PageStart.ToString(System.Globalization.CultureInfo.InvariantCulture), out var paged) && paged.Count > 0)
        {
            return paged;
        }

        return blocks.TakenSidebars.TryGetValue(key, out var found) && found.Count > 0 ? found : null;
    }
}
