using System.Globalization;
using System.Text;

namespace Codex.ContentImport.Degrees;

/// <summary>
/// What the creature resolution did: the stat blocks, their abilities by band and their Strikes; the language names kept (a shipped language) and filtered out (any other, Q5) and the notes after a
/// languages line's semicolon that were dropped; the spell names that became an id and those that stayed text; and the creatures with and without their own paragraph.
/// </summary>
public sealed record CreatureCounts(int StatBlocks, int Interaction, int Defense, int Offense, int Strikes, int LanguagesKept, int LanguagesFiltered, int LanguageNotes, int SpellsLinked, int SpellsText,
    int WithDescription, int WithoutDescription, int UnapprovedMisses = 0, int BookRefs = 0);

public static partial class ImportPipeline
{
    private static readonly string[] Sizes = { "tiny", "small", "medium", "large", "huge", "gargantuan" };
    private static readonly string[] Rarities = { "uncommon", "rare", "unique" };

    /// <summary>The suffix a language's id takes when its name's slug is the id of an entry of another type (see <see cref="EntriesStage.ActionIdSuffix"/>).</summary>
    public const string LanguageIdSuffix = "-language";

    /// <summary>The id a name's slug has among <paramref name="ids"/>: the slug itself, else the slug with the type's suffix, else null.</summary>
    private static string? IdOf(HashSet<string> ids, string slug, string suffix) => ids.Contains(slug) ? slug : ids.Contains(slug + suffix) ? slug + suffix : null;

    /// <summary>
    /// After redaction, against the entries the pack ships (approved, or the creature is not approved either) and those the other pack holds. A language a row dropped is no longer shipped, so by Q5 it
    /// leaves the creature's languages (counted as filtered). A trait key or a spell id a row dropped or renamed is a link to nothing: an approved creature fails the run, and one not approved yet is
    /// counted, for the review before it is approved. Returns (languages filtered here, links of unapproved creatures that point at nothing).
    /// </summary>
    public static (int LanguagesFiltered, int UnapprovedMisses) CheckCreatureLinks(IEnumerable<(ParsedEntry Parsed, FinalEntry Final)> kept, IReadOnlyDictionary<string, List<OtherPackEntry>>? other)
    {
        var pairs = kept.ToList();
        var finalById = pairs.Select(p => p.Final).ToDictionary(e => e.Id, StringComparer.Ordinal);
        int filtered = 0, unapproved = 0;
        foreach (var (source, creature) in pairs.Where(p => p.Final.Type == "creature" && p.Parsed.Creature != null))
        {
            bool Ships(string id, string type, string folder) =>
                (finalById.TryGetValue(id, out var e) && e.Type == type && (e.Approved || !creature.Approved)) || (other?.TryGetValue(id, out var held) == true && held.Any(h => h.Folder == folder));

            var languages = source.Creature!.LinkedLanguages.Where(l => Ships(l, "language", "languages")).ToList();
            if (languages.Count != source.Creature.LinkedLanguages.Count)
            {
                filtered += source.Creature.LinkedLanguages.Count - languages.Count;
                creature.Raw.RemoveAll(r => r.Label == "languages");
                if (languages.Count > 0)
                {
                    creature.Raw.Add(new LabelledText("languages", "[" + string.Join(", ", languages) + "]"));
                }
            }

            var missing = creature.Traits.Where(t => !Ships(t, "trait", "traits")).Select(t => "trait " + t)
                .Concat(source.Creature.LinkedSpells.Where(s => !Ships(s, "spell", "spells")).Select(s => "spell " + s))
                .ToList();
            if (missing.Count > 0 && creature.Approved)
            {
                throw new DegreesException($"Creature {creature.Id} names {missing[0]}, which no shipped entry has after redaction (a row dropped or renamed it).");
            }

            unapproved += missing.Count;
        }

        return (filtered, unapproved);
    }

    /// <summary>
    /// Writes the parts of each creature that need the shipped entries: every trait of its trait line must be a trait key of this run or of the other pack (else the run fails), and its size and rarity are
    /// repeated from them; its languages keep only the names of shipped <c>language</c> entries (Q5: the rest are dropped and counted); its spellcasting rows name a spell by id where a shipped spell has the
    /// name's slug, and keep the name as written otherwise (counted). Returns null when the run has no creature.
    /// </summary>
    public static CreatureCounts? ResolveCreatures(List<ParsedEntry> parsed, IReadOnlyDictionary<string, List<OtherPackEntry>>? other)
    {
        var creatures = parsed.Where(e => e.Type == "creature" && e.Creature != null).ToList();
        if (creatures.Count == 0)
        {
            return null;
        }

        HashSet<string> Ids(string type, string folder) =>
            parsed.Where(e => e.Type == type).Select(e => e.Id).Concat(other?.Where(kv => kv.Value.Any(h => h.Folder == folder)).Select(kv => kv.Key) ?? Enumerable.Empty<string>()).ToHashSet(StringComparer.Ordinal);
        var traits = Ids("trait", "traits");
        var languages = Ids("language", "languages");
        var spells = Ids("spell", "spells");
        int kept = 0, filtered = 0, notes = 0, linked = 0, text = 0;
        var unknownTraits = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var c in creatures)
        {
            unknownTraits.UnionWith(c.Traits.Where(t => !traits.Contains(t)).Select(_ => c.Id));
            if (c.Traits.FirstOrDefault(Sizes.Contains) is { } size)
            {
                c.Raw.Add(new LabelledText("size", size));
            }

            if (c.Traits.FirstOrDefault(Rarities.Contains) is { } rarity)
            {
                c.Raw.Add(new LabelledText("rarity", rarity));
            }

            var ids = c.Creature!.Languages.Select(l => IdOf(languages, EntriesStage.Slug(l), LanguageIdSuffix)).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
            c.Creature.LinkedLanguages = ids;
            kept += ids.Count;
            filtered += c.Creature.Languages.Count - ids.Count;
            notes += c.Creature.LanguageNotes;
            if (ids.Count > 0)
            {
                c.Raw.Add(new LabelledText("languages", "[" + string.Join(", ", ids) + "]"));
            }

            if (c.Creature.Spellcasting.Count > 0)
            {
                var rows = new StringBuilder();
                foreach (var s in c.Creature.Spellcasting)
                {
                    rows.Append("\n      - tradition: ").Append(s.Tradition).Append("\n        kind: ").Append(s.Kind);
                    if (s.Dc != null)
                    {
                        rows.Append("\n        dc: ").Append(s.Dc.Value.ToString(CultureInfo.InvariantCulture));
                    }

                    if (s.Attack != null)
                    {
                        rows.Append("\n        attack: ").Append(s.Attack.Value.ToString(CultureInfo.InvariantCulture));
                    }

                    rows.Append("\n        ranks:");
                    foreach (var r in s.Ranks)
                    {
                        // The row's keys: the rank (left out when the book gives none), the cantrip and constant marks, then the spells.
                        var keys = new List<string>();
                        if (r.Rank > 0)
                        {
                            keys.Add("rank: " + r.Rank.ToString(CultureInfo.InvariantCulture));
                        }

                        if (r.Cantrips)
                        {
                            keys.Add("cantrips: true");
                        }

                        if (r.Constant)
                        {
                            keys.Add("constant: true");
                        }

                        if (r.Slots != null)
                        {
                            keys.Add("slots: " + r.Slots.Value.ToString(CultureInfo.InvariantCulture));
                        }

                        keys.Add("spells: [" + string.Join(", ", r.Spells.Select(sp =>
                        {
                            var id = IdOf(spells, EntriesStage.Slug(sp.Name), EntriesStage.SpellIdSuffix);
                            if (id != null)
                            {
                                linked++;
                                c.Creature.LinkedSpells.Add(id);
                            }
                            else
                            {
                                text++;
                            }

                            var value = id ?? EntriesStage.Quote(sp.Name);
                            return sp.Uses == null && sp.Note == null ? value
                                : "{ spell: " + value + (sp.Uses != null ? ", uses: " + sp.Uses.Value.ToString(CultureInfo.InvariantCulture) : string.Empty) + (sp.Note != null ? ", note: " + EntriesStage.Quote(sp.Note) : string.Empty) + " }";
                        })) + "]");
                        rows.Append("\n          - ").Append(string.Join("\n            ", keys));
                    }
                }

                c.Raw.Add(new LabelledText("spellcasting", rows.ToString()));
            }
        }

        if (unknownTraits.Count > 0)
        {
            throw new DegreesException($"{unknownTraits.Count} stat block(s) have a trait that is neither a trait of this run nor of the other pack (the first: {unknownTraits.First()}).");
        }

        // The book references each row's stat blocks lost must be the number the row pins (see EntriesStage.BookRef).
        foreach (var row in creatures.GroupBy(c => c.RowNumber))
        {
            var refs = row.Sum(c => c.Creature!.BookRefs);
            var pinned = row.First().Creature!.RowBookRefs;
            if (refs != pinned)
            {
                throw new DegreesException($"The stat blocks of row {row.Key} lost {refs} book reference(s), and the row's bookRefs is {pinned}: review what the pattern takes, then pin the new number.");
            }
        }

        var abilities = creatures.SelectMany(c => c.Features).ToList();
        var strikes = creatures.Sum(c => c.Raw.Where(r => r.Label == "strikes").Sum(r => r.Text.Split("\n      - ", StringSplitOptions.RemoveEmptyEntries).Length));
        var described = creatures.Count(c => c.Paragraphs.Count > 0);
        return new CreatureCounts(creatures.Count, abilities.Count(a => a.Band == "interaction"), abilities.Count(a => a.Band == "defense"), abilities.Count(a => a.Band == "offense"), strikes,
            kept, filtered, notes, linked, text, described, creatures.Count - described, BookRefs: creatures.Sum(c => c.Creature!.BookRefs));
    }
}
