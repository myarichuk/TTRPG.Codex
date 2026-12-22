using Codex.ContentImport.Pdf;

namespace Codex.ContentImport.Degrees;

/// <param name="Sidebars">The sidebars of definitions the rows take.</param>
/// <param name="Read">The definitions the sidebars hold.</param>
/// <param name="Taken">The entries made from them.</param>
/// <param name="Rules">Of those, the ones that are rules, not traits.</param>
/// <param name="Repeated">The definitions not made twice: a trait of the glossary, or the same box of another class.</param>
/// <param name="Lead">The paragraphs before the first definition of a sidebar, read past.</param>
/// <param name="Clashing">The trait definitions left in their sidebar because an entry of another type has the id (the trait's key is its id).</param>
public sealed record SidebarTraitCounts(int Sidebars, int Read, int Taken, int Rules, int Repeated, int Lead, List<string> Clashing);

/// <param name="Rules">The rules whose labelled paragraphs define traits.</param>
/// <param name="Read">The definitions those paragraphs hold.</param>
/// <param name="Taken">The trait entries made from them.</param>
/// <param name="Already">The definitions not made twice: a trait of that id exists.</param>
/// <param name="Clashing">The definitions left in their rule because an entry of another type has the id (the trait's key is its id): their ids.</param>
public sealed record RuleTraitCounts(int Rules, int Read, int Taken, int Already, List<string> Clashing);

/// <param name="Used">The distinct trait keys that weapons, armor, shields and gear carry.</param>
/// <param name="Defined">Of those, the keys that have a trait entry.</param>
/// <param name="Undefined">The keys that have none (game words only: the book defines no such trait in the sections taken).</param>
public sealed record TraitKeyCounts(int Used, int Defined, List<string> Undefined);

public static partial class ImportPipeline
{
    /// <summary>
    /// The second count of the rules whose labelled paragraphs define traits (<see cref="TakeRow.TraitDefinitions"/>): the definitions read from each rule again, against the trait entries the run made from it.
    /// Each is an entry of the rule's own, or the trait of that id exists already; one that is neither fails the run.
    /// </summary>
    public static RuleTraitCounts CheckRuleTraits(IReadOnlyList<TakenRange> ranges, IReadOnlyList<ParsedEntry> parsed)
    {
        int rules = 0, read = 0, taken = 0, already = 0;
        var clashing = new List<string>();
        foreach (var range in ranges.Where(r => r.Row.TraitDefinitions.Count > 0))
        {
            var path = range.Row.PathOf(range);
            var spec = range.Row.TraitDefinitions.FirstOrDefault(t => t.Path.SequenceEqual(path, StringComparer.OrdinalIgnoreCase));
            if (spec == null)
            {
                continue;
            }

            var source = SpanText.Normalize(range.Row.Book + " > " + string.Join(" > ", path.Where(s => !SpinePaths.IsHashSegment(s))));
            var rule = parsed.FirstOrDefault(e => e.Type == "rule" && e.RowNumber == range.RowNumber && e.Source == source)
                ?? throw new DegreesException($"Chapter {range.Row.Chapter}: a rule whose paragraphs define traits is not among the entries.");
            var scan = EntriesStage.ScanRuleDefinitions(rule, spec);
            if (scan.Definitions.Count == 0)
            {
                throw new DegreesException($"Chapter {range.Row.Chapter}: the rule '{rule.Name}' is named for trait definitions and holds none; the reader failed, or the row names the wrong rule.");
            }

            rules++;
            foreach (var definition in scan.Definitions)
            {
                read++;
                var id = EntriesStage.Slug(definition.Name);
                if (parsed.Any(e => e.Type == "trait" && e.Id == id && e.Source == source && e.RowNumber == range.RowNumber))
                {
                    taken++;
                }
                else if (parsed.Any(e => e.Type == "trait" && e.Id == id))
                {
                    already++;
                }
                else if (parsed.Any(e => e.Id == id))
                {
                    clashing.Add(id);
                }
                else
                {
                    throw new DegreesException($"Chapter {range.Row.Chapter}: a trait definition of a rule ({id}) is in no trait entry.");
                }
            }
        }

        return new RuleTraitCounts(rules, read, taken, already, clashing);
    }

    /// <summary>The trait keys that weapons, armor, shields and gear carry, against the trait entries: how many have a definition, and which have none.</summary>
    public static TraitKeyCounts CheckTraitKeys(IEnumerable<ParsedEntry> entries)
    {
        var all = entries.ToList();
        var defined = all.Where(e => e.Type == "trait").Select(e => e.Id).ToHashSet(StringComparer.Ordinal);
        var used = all.Where(e => e.Type is "weapon" or "armor" or "gear").SelectMany(e => e.Traits).Select(EntriesStage.Slug).Distinct(StringComparer.Ordinal).OrderBy(k => k, StringComparer.Ordinal).ToList();
        return new TraitKeyCounts(used.Count, used.Count(defined.Contains), used.Where(k => !defined.Contains(k)).ToList());
    }

    /// <summary>
    /// The second count of the sidebars a row takes as definitions (<see cref="TakeRow.SidebarTraits"/>): the definitions read from each sidebar again, against the entries the run made. Each is an entry of its
    /// own, or repeats one that exists (an entry of the same id and type); a definition with neither fails the run.
    /// </summary>
    public static SidebarTraitCounts CheckSidebarTraits(BlocksResult blocks, IReadOnlyList<SpineNode> spine, IReadOnlyList<TakenRange> ranges, IReadOnlyList<ParsedEntry> parsed)
    {
        var compounds = EntriesStage.Compounds(blocks, ranges);
        int sidebars = 0, read = 0, taken = 0, rules = 0, repeated = 0, lead = 0;
        var clashing = new List<string>();
        foreach (var range in ranges.Where(r => r.Row.SidebarTraits.Count > 0 && r.PathNumber == 1))
        {
            var usedVariants = new HashSet<SidebarVariant>();
            foreach (var path in range.Row.SidebarTraits)
            {
                var (node, title) = ResolveSidebar(spine, path) ?? throw new DegreesException($"Chapter {range.Row.Chapter}: a sidebar path of the row must be one sidebar of the book.");
                title = title.TrimStart('=');
                var found = EntriesStage.FindTakenSidebar(blocks, node, title) ?? throw new DegreesException($"Chapter {range.Row.Chapter}: the sidebar the row takes ({title}) was not found among the page's blocks.");
                var scan = EntriesStage.ScanSidebarDefinitions(range.Row, found, title, compounds);
                if (scan.Definitions.Count == 0)
                {
                    throw new DegreesException($"Chapter {range.Row.Chapter}: the sidebar the row takes as definitions ({title}) holds none; the reader failed, or the row names the wrong box.");
                }

                sidebars++;
                lead += scan.Lead;
                foreach (var definition in scan.Definitions)
                {
                    read++;
                    var variant = range.Row.SidebarVariants.FirstOrDefault(v => v.Term.Equals(definition.Name, StringComparison.OrdinalIgnoreCase) && v.Path.SequenceEqual(path, StringComparer.OrdinalIgnoreCase));
                    if (variant != null)
                    {
                        usedVariants.Add(variant);
                    }

                    var asRule = definition.AsRule || variant != null;
                    var type = asRule ? "rule" : "trait";
                    var id = EntriesStage.Slug(variant?.Name ?? definition.Name);
                    var source = SpanText.Normalize(range.Row.Book + " > " + string.Join(" > ", path.Select(s => SpinePaths.IsHashSegment(s) ? "Sidebar" : s)));
                    if (parsed.Any(e => e.Id == id && e.Type == type && e.Source == source && e.RowNumber == range.RowNumber))
                    {
                        taken++;
                        rules += asRule ? 1 : 0;
                    }
                    else if (parsed.Any(e => e.Id == id && e.Type == type))
                    {
                        repeated++;
                    }
                    else if (!asRule && parsed.Any(e => e.Id == id))
                    {
                        clashing.Add(id);
                    }
                    else
                    {
                        throw new DegreesException($"Chapter {range.Row.Chapter}: a definition of a sidebar ({id}) is in no entry (a trait of the same id is made earlier, or this entry is).");
                    }
                }
            }

            if (range.Row.SidebarVariants.FirstOrDefault(v => !usedVariants.Contains(v)) is { } unused)
            {
                throw new DegreesException($"Chapter {range.Row.Chapter}: the variant '{unused.Name}' names a term that its sidebar does not hold.");
            }
        }

        return new SidebarTraitCounts(sidebars, read, taken, rules, repeated, lead, clashing);
    }
}
