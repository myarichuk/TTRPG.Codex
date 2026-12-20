using YamlDotNet.Serialization;

namespace Codex.ContentImport.Degrees;

/// <summary>One entry of another pack of the system, as far as the cross-pack check reads it: its folder (which is its type's) and its description.</summary>
public sealed record OtherPackEntry(string Folder, string Description);

/// <summary>
/// What the cross-pack check did to a run of the monster book against the player book's pack: traits that pack holds in the same words and in other words (both read once, from that pack), rituals and
/// languages it holds (not repeated), and entries whose id that pack gives an entry of another type (they take their type as a suffix, as entries of two types in one run do).
/// </summary>
public sealed record CrossPackCounts(int TraitsSame, int TraitsDiffering, int RitualsHeld, int LanguagesHeld, int Suffixed);

public static partial class ImportPipeline
{
    /// <summary>The entries of a pack folder by id (an id may be in several folders, one per type), read from each <c>&lt;folder&gt;/&lt;folder&gt;.yaml</c>. Empty when the folder does not exist.</summary>
    public static Dictionary<string, List<OtherPackEntry>> ReadOtherPack(string? packDir)
    {
        var result = new Dictionary<string, List<OtherPackEntry>>(StringComparer.Ordinal);
        if (packDir == null || !Directory.Exists(packDir))
        {
            return result;
        }

        var yaml = new DeserializerBuilder().IgnoreUnmatchedProperties().Build();
        foreach (var dir in Directory.GetDirectories(packDir).OrderBy(d => d, StringComparer.Ordinal))
        {
            var folder = Path.GetFileName(dir);
            var file = Path.Combine(dir, folder + ".yaml");
            if (!File.Exists(file))
            {
                continue;
            }

            foreach (var item in yaml.Deserialize<List<Dictionary<string, object?>>>(File.ReadAllText(file)) ?? new List<Dictionary<string, object?>>())
            {
                if (item.TryGetValue("id", out var id) && id is string key)
                {
                    var description = item.TryGetValue("description", out var d) && d is string text ? text : string.Empty;
                    if (!result.TryGetValue(key, out var list))
                    {
                        result[key] = list = new List<OtherPackEntry>();
                    }

                    list.Add(new OtherPackEntry(folder, description));
                }
            }
        }

        return result;
    }

    /// <summary>
    /// Counts every <c>terms</c> range two ways: the definitions its scan found (one entry each, before the check against the other pack) and the bold line starts at a block's edge
    /// (<see cref="EntriesStage.BoldLineStarts"/>). They must agree, or the run fails with both counts. Returns the (definitions, bold starts) pairs.
    /// </summary>
    public static List<(int Definitions, int BoldStarts)> CheckTermCounts(BlocksResult blocks, IEnumerable<TakenRange> ranges, IReadOnlyList<ParsedEntry> parsed)
    {
        var compared = new List<(int, int)>();
        foreach (var range in ranges.Where(r => r.Row.Parser == "terms"))
        {
            var slice = range.BlocksIn(blocks);
            var definitions = EntriesStage.ScanTerms(slice, range.Row.ArtLabels).Definitions.Count;
            var starts = EntriesStage.BoldLineStarts(slice, range.Row.ArtLabels);
            compared.Add((definitions, starts));
            if (definitions != starts)
            {
                throw new DegreesException($"Chapter {range.Row.Chapter}, path {range.PathNumber}: the scan found {definitions} definitions but {starts} body lines at a block's edge open with a bold run, so a term was missed or a line was taken for one.");
            }
        }

        return compared;
    }

    /// <summary>The words of a text for comparing two printings: normalized, the spaces collapsed, the case ignored.</summary>
    private static string TextWords(string text) => string.Join(' ', SpanText.Normalize(text).ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>
    /// Checks a run's parsed entries against the entries of another pack of the system (the player book's, for a run of the monster book), before redaction, and takes out what that pack already holds:
    /// a trait of the same id is read once from that pack, whether its words are the same or not (a terms row's <see cref="TakeRow.DifferingWords"/> must give how many differ, so a wording that changes is
    /// seen); a ritual (a spell) or a language of the same id is not repeated. An entry whose id that pack gives an entry of another type takes its own type as a suffix; any other entry whose id that pack
    /// already holds in its own type fails the run, as one id would name two entries.
    /// </summary>
    public static CrossPackCounts CheckOtherPack(List<ParsedEntry> parsed, IReadOnlyList<TakenRange> ranges, IReadOnlyDictionary<string, List<OtherPackEntry>> other)
    {
        int same = 0, differing = 0, rituals = 0, languages = 0, suffixed = 0;
        var differingByRow = new Dictionary<int, int>();
        foreach (var e in parsed.ToList())
        {
            if (!other.TryGetValue(e.Id, out var held))
            {
                continue;
            }

            var sameType = held.FirstOrDefault(h => h.Folder == e.Folder);
            if (sameType != null)
            {
                switch (e.Type)
                {
                    case "trait":
                        if (TextWords(sameType.Description) == TextWords(e.Render()))
                        {
                            same++;
                        }
                        else
                        {
                            differing++;
                            differingByRow[e.RowNumber] = differingByRow.GetValueOrDefault(e.RowNumber) + 1;
                        }

                        parsed.Remove(e);
                        continue;
                    case "spell":
                        rituals++;
                        parsed.Remove(e);
                        continue;
                    case "language":
                        languages++;
                        parsed.Remove(e);
                        continue;
                    default:
                        throw new DegreesException($"Chapter {e.Chapter}: the {e.Type} {e.Id} has an id the other pack already gives an entry of the same type; rename it in the row.");
                }
            }

            e.Id += "-" + e.Type;
            suffixed++;
            if (other.ContainsKey(e.Id) || parsed.Count(p => p.Id == e.Id) > 1)
            {
                throw new DegreesException($"Chapter {e.Chapter}: the {e.Type} {e.Id} still names an entry already held after taking its type as a suffix.");
            }
        }

        // Every terms row of traits states how many of its definitions the other pack words otherwise: a count that changes means a printing or a redaction changed, and a reviewer looks again.
        foreach (var row in ranges.Where(r => r.Row.Parser == "terms" && r.Row.Target == "trait").Select(r => (r.RowNumber, r.Row)).Distinct())
        {
            var found = differingByRow.GetValueOrDefault(row.RowNumber);
            if (found != (row.Row.DifferingWords ?? 0))
            {
                throw new DegreesException($"Chapter {row.Row.Chapter}: {found} trait(s) the other pack holds are worded otherwise there, and the row's differingWords says {row.Row.DifferingWords ?? 0}.");
            }
        }

        return new CrossPackCounts(same, differing, rituals, languages, suffixed);
    }
}
