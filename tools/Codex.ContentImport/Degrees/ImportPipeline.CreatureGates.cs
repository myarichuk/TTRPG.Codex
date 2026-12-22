using System.Text.RegularExpressions;
using Codex.ContentImport.Pdf;

namespace Codex.ContentImport.Degrees;

/// <summary>What the creature name gate found: the name words it checked, those that failed (by entry, for the work-folder review list only) and the family titles it left off.</summary>
public sealed record CreatureNameGate(int Words, int Kinds, int Rare, int Never, List<(string EntryId, string Word)> Failures, int FamiliesDropped, int FamilyWordsFailed);

public static partial class ImportPipeline
{
    /// <summary>How often a word is a kind (in lowercase) before the name gate passes it: the kind test of the waivers (see the design's "How the gate decides").</summary>
    public const int KindAfter = 3;

    /// <summary>How many times each word appears in lowercase anywhere in the book's text (see <see cref="CommonWords"/>, which keeps those that reach a threshold).</summary>
    public static Dictionary<string, int> LowercaseCounts(BlocksResult blocks)
    {
        var lower = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var block in blocks.Blocks.Concat(blocks.Dropped ?? new List<Block>()).Concat(blocks.TakenSidebars?.Values.SelectMany(b => b) ?? Enumerable.Empty<Block>()))
        {
            foreach (var word in block.Lines.SelectMany(PackWordCheck.Words).Where(w => !char.IsUpper(w[0])).Select(w => w.ToLowerInvariant()))
            {
                lower[word] = lower.GetValueOrDefault(word) + 1;
            }
        }

        return lower;
    }

    /// <summary>
    /// How many times each word is capitalized in the middle of a sentence of the book's prose and stat lines (after a lowercase word, a comma, a semicolon or a parenthesis), by its lowercase form.
    /// Headings are not prose: their title case says nothing.
    /// </summary>
    public static Dictionary<string, int> MidSentenceCapitals(BlocksResult blocks)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var block in blocks.Blocks.Concat(blocks.Dropped ?? new List<Block>()).Concat(blocks.TakenSidebars?.Values.SelectMany(b => b) ?? Enumerable.Empty<Block>()).Where(b => b.Role is "rules" or "body"))
        {
            var text = SpanText.Normalize(string.Join(' ', block.Lines));
            foreach (Match m in Regex.Matches(text, @"(?<=[a-z,;)] )[A-Z][a-z'’-]+", RegexOptions.CultureInvariant))
            {
                var word = m.Value.TrimEnd('\'', '’', '-').ToLowerInvariant();
                counts[word] = counts.GetValueOrDefault(word) + 1;
            }
        }

        return counts;
    }

    /// <summary>A count over a word and its plurals (the book writes a kind in either number).</summary>
    private static int Forms(IReadOnlyDictionary<string, int> counts, string word) => counts.GetValueOrDefault(word) + counts.GetValueOrDefault(word + "s") + counts.GetValueOrDefault(word + "es");

    /// <summary>
    /// The proper-noun gate on creature names and family titles. A word of a creature's final name (after the redaction rows renamed or dropped it) passes only when the book writes it in lowercase at
    /// least <see cref="KindAfter"/> times, so it is a kind and not a name the setting coined. A word that fails is a review item: an approved creature fails the run, one not approved yet is listed
    /// for the review (the rows that rename or drop it). A family title with a word that fails is left off the creature (the drop rule for family titles), and counted.
    /// </summary>
    public static CreatureNameGate CheckCreatureNames(IReadOnlyDictionary<string, int> lowercase, IReadOnlyDictionary<string, int> capitals, List<FinalEntry> final)
    {
        int words = 0, kinds = 0, rare = 0, never = 0, familiesDropped = 0, familyWords = 0;
        var failures = new List<(string, string)>();
        // A proper noun: the book never writes the word (in either number) in lowercase, and capitalizes it in the middle of a sentence.
        bool Name(string w) => Forms(lowercase, w) == 0 && Forms(capitals, w) > 0;
        foreach (var creature in final.Where(e => e.Type == "creature"))
        {
            foreach (var word in PackWordCheck.Words(creature.Name).Select(w => w.ToLowerInvariant()).Where(w => w.Length > 1 && !w.Any(char.IsDigit)).Distinct(StringComparer.Ordinal))
            {
                words++;
                var count = Forms(lowercase, word);
                if (count >= KindAfter)
                {
                    kinds++;
                }
                else if (count > 0)
                {
                    rare++;
                }
                else if (!Name(word))
                {
                    never++; // in headings and at sentence starts only
                }
                else
                {
                    failures.Add((creature.Id, word));
                }
            }

            var family = creature.Extracted.FirstOrDefault(x => x.Label == "family");
            if (family != null && PackWordCheck.Words(family.Text).Select(w => w.ToLowerInvariant()).Where(w => w.Length > 1).Count(Name) is var bad and > 0)
            {
                familyWords += bad;
                familiesDropped++;
                creature.Extracted.Remove(family);
            }
        }

        if (final.Where(e => e.Type == "creature" && e.Approved).Select(e => e.Id).Intersect(failures.Select(f => f.Item1)).FirstOrDefault() is { } approved)
        {
            throw new DegreesException($"Creature {approved} has a name word the book only ever capitalizes in the middle of a sentence (a name, not a kind): a redaction row must rename it to a plain description or drop it.");
        }

        return new CreatureNameGate(words, kinds, rare, never, failures, familiesDropped, familyWords);
    }

    /// <summary>
    /// The sentences of a creature's own paragraph that are setting text: those with a capitalized word after the sentence's first word that the book does not write in lowercase
    /// <see cref="KindAfter"/> times (a person, a place, a people, a group), other than a word of the creature's own name; and those that say a word of the name the creature does not ship under
    /// (<paramref name="coined"/>: the other half of an "A (B)" heading it is named by the plain half of), in any case and either number, anywhere in the sentence; and those with two capitalized
    /// words in a row that <paramref name="deniedPair"/> holds (a name of the left-out text made of two ordinary words).
    /// </summary>
    public static List<bool> SettingSentences(string paragraph, IReadOnlyDictionary<string, int> lowercase, IEnumerable<string> ownWords, Func<string, bool>? denied = null, IEnumerable<string>? coined = null,
        Func<string, string, bool>? deniedPair = null)
    {
        var own = ownWords.Select(w => w.ToLowerInvariant()).ToHashSet(StringComparer.Ordinal);
        var coinedForms = (coined ?? Enumerable.Empty<string>()).Select(w => w.ToLowerInvariant()).SelectMany(w => new[] { w, w + "s", w + "es" }).ToHashSet(StringComparer.Ordinal);
        var result = new List<bool>();
        foreach (var s in SpanText.Sentences(paragraph))
        {
            var sentence = paragraph.Substring(s.Start, s.Length);
            var words = PackWordCheck.Words(sentence).Select(w => w.TrimEnd('\'', '’')).ToList();
            var pair = deniedPair != null && words.Zip(words.Skip(1)).Any(p => p.First.Length > 0 && p.Second.Length > 0 && char.IsUpper(p.First[0]) && char.IsUpper(p.Second[0])
                && !(own.Contains(p.First.ToLowerInvariant()) && own.Contains(p.Second.ToLowerInvariant())) && deniedPair(p.First.ToLowerInvariant(), p.Second.ToLowerInvariant()));
            result.Add(pair || words.Any(w => coinedForms.Contains(w.ToLowerInvariant())) || words.Skip(1)
                .Any(w => w.Length > 1 && char.IsUpper(w[0]) && !own.Contains(w.ToLowerInvariant()) && (Forms(lowercase, w.ToLowerInvariant()) < KindAfter || (denied?.Invoke(w.ToLowerInvariant()) ?? false))));
        }

        return result;
    }

    /// <summary>
    /// The description rule (Q9). A sentence of a creature's own paragraph that is setting text (see <see cref="SettingSentences"/>; with <paramref name="denied"/>, a word on the denylist, a name the
    /// book's left-out text says, counts too) is taken out. A paragraph that is mostly setting text, half its sentences or more, gets no description at all, so its card is the stat block alone. Both
    /// happen before redaction. Returns (paragraphs taken off, sentences taken out of the others).
    /// </summary>
    public static (int Dropped, int SentencesCut) DropSettingDescriptions(IEnumerable<ParsedEntry> creatures, IReadOnlyDictionary<string, int> lowercase, Func<string, bool>? denied = null,
        Func<string, string, bool>? deniedPair = null, List<string>? removed = null)
    {
        int dropped = 0, cut = 0;
        foreach (var c in creatures.Where(c => c.Paragraphs.Count > 0))
        {
            var text = string.Join(' ', c.Paragraphs);
            var spans = SpanText.Sentences(text).ToList();
            var nameWords = PackWordCheck.Words(c.Name).Select(w => w.ToLowerInvariant()).ToHashSet(StringComparer.Ordinal);
            var coined = (c.Creature?.TableKeys ?? new List<string>()).SelectMany(PackWordCheck.Words).Select(w => w.ToLowerInvariant()).Where(w => w.Length > 1 && !nameWords.Contains(w)).Distinct(StringComparer.Ordinal);
            var setting = SettingSentences(text, lowercase, nameWords, denied, coined, deniedPair);
            if (spans.Count == 0 || setting.Count(s => s) == 0)
            {
                continue;
            }

            c.Parts.RemoveAll(p => p.Label.Length == 0 && c.Paragraphs.Contains(p.Text));
            c.Paragraphs.Clear();
            if (setting.Count(s => s) * 2 >= spans.Count)
            {
                dropped++;
                // The text taken off is read and dropped, so it counts as left-out text for the hash lists (that is where the setting's names are).
                removed?.Add(text);
                continue;
            }

            removed?.AddRange(spans.Where((_, i) => setting[i]).Select(s => text.Substring(s.Start, s.Length).Trim()));

            var kept = string.Join(' ', spans.Where((_, i) => !setting[i]).Select(s => text.Substring(s.Start, s.Length).Trim()));
            cut += setting.Count(s => s);
            c.Paragraphs.Add(kept);
            c.Parts.Add(new LabelledText(string.Empty, kept));
        }

        return (dropped, cut);
    }

    /// <summary>The ids of the stat blocks the last <see cref="CheckLevelTable"/> did not find under their level (for the work-folder aid).</summary>
    [ThreadStatic]
    public static List<string>? LastUnverified;

    /// <summary>
    /// The level-table cross-check: each stat block's level must equal its row in the book's table of creatures by level. The table's columns run into each other in the text, so each line is read as
    /// a left part (a row of the column whose levels it is under) and a right part after a page number (a row of the next column, whose own level headings run in the right parts). A row is matched to
    /// the stat block whose name (its title line, heading or a half of an "A (B)" heading) is the longest one it starts with. A stat block found under another level and never under its own fails the
    /// run. Names are compared in memory only. Returns (found under its level, never found under a level).
    /// </summary>
    /// <summary>
    /// A creature named by the plain half of its heading (Q4) keeps its abilities' text, and that text may call it by the coined half, in any case or number (the gates read capitals only).
    /// Each such word, as <see cref="DropSettingDescriptions"/> finds it (a word of the title line or heading that the shipped name does not say), is said as the creature's shipped name in
    /// lowercase, with its plural or possessive ending kept, and a capital where the book had one. The same is done in the abilities' names, the Strikes and their riders, and the items line, so
    /// a rider still names its ability. A kind word right after the term that is the shipped name's last word is taken with it, so it is not said twice. Returns how many words were said so.
    /// </summary>
    public static int SayOwnCoinedNamesPlainly(IEnumerable<ParsedEntry> creatures)
        => SayOwnCoinedNamesPlainlyCore(creatures);

    /// <summary>How many times the last <see cref="SayOwnCoinedNamesPlainly"/> took the kind word after a coined name (the shipped name's last word) so it is not said twice.</summary>
    [ThreadStatic]
    public static int LastKindWordsSwallowed;

    private static int SayOwnCoinedNamesPlainlyCore(IEnumerable<ParsedEntry> creatures)
    {
        var list = creatures.ToList();
        // Each creature's coined terms: the parts of its title line and heading (whole, or word by word) that are made only of words its shipped name does not say.
        var terms = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var c in list)
        {
            var nameWords = PackWordCheck.Words(c.Name).Select(w => w.ToLowerInvariant()).ToHashSet(StringComparer.Ordinal);
            var keys = c.Creature?.TableKeys ?? new List<string>();
            var coined = keys.Where(k => PackWordCheck.Words(k).All(w => !nameWords.Contains(w.ToLowerInvariant())))
                .Concat(keys.SelectMany(PackWordCheck.Words).Where(w => !nameWords.Contains(w.ToLowerInvariant())))
                .Select(t => t.Trim().ToLowerInvariant()).Where(t => t.Length > 1);
            foreach (var t in coined)
            {
                if (!terms.TryGetValue(t, out var names))
                {
                    terms[t] = names = new HashSet<string>(StringComparer.Ordinal);
                }

                names.Add(c.Name.ToLowerInvariant());
            }
        }

        // A term two creatures share says no one creature: it is left for the rows. The rest name one creature each, whichever entry's text says them.
        var plainOf = terms.Where(kv => kv.Value.Count == 1).ToDictionary(kv => kv.Key, kv => kv.Value.First(), StringComparer.Ordinal);
        if (plainOf.Count == 0)
        {
            return 0;
        }

        // A term with a Latin ending has an irregular plural too ("-us" to "-i"): said as the shipped name's plural.
        var irregular = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (term, plainName) in plainOf.Where(kv => kv.Key.Length > 3 && kv.Key.EndsWith("us", StringComparison.Ordinal)).ToList())
        {
            var plural = term[..^2] + "i";
            if (plainOf.TryAdd(plural, plainName))
            {
                irregular.Add(plural);
            }
        }

        // The word after the term is taken too: when it is the shipped name's last word (the kind word the book put after the coined name), it is not said twice.
        var pattern = new Regex(@"(?:\b(?<art>[Aa]n?) )?\b(?<term>" + string.Join('|', plainOf.Keys.OrderByDescending(t => t.Length).Select(Regex.Escape)) + @")(?<end>es|s)?\b(?<next> (?<word>[A-Za-z]+)\b)?",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var count = 0;
        var titleCase = false;
        LastKindWordsSwallowed = 0;
        string Say(string text) => pattern.Replace(text, m =>
        {
            count++;
            var plain = plainOf[m.Groups["term"].Value.ToLowerInvariant()];
            var plural = m.Groups["end"].Success || irregular.Contains(m.Groups["term"].Value.ToLowerInvariant());
            var next = m.Groups["next"].Value;
            var last = plain.Split(' ')[^1];
            if (m.Groups["word"].Success && m.Groups["word"].Value.ToLowerInvariant() is var nextWord && (nextWord == last || nextWord == last + "s" || nextWord == last + "es"))
            {
                plural |= nextWord != last;
                next = string.Empty;
                LastKindWordsSwallowed++;
            }

            var said = plain + (plural ? "s" : string.Empty);
            var term = m.Groups["term"].Value;
            if (char.IsUpper(term[0]))
            {
                // A capitalized term (an ability's name, a sentence's start) keeps its capital; a term in an ability name says every word with one, as the name's other words do.
                said = string.Join(' ', said.Split(' ').Select((w, i) => w.Length > 0 && (i == 0 || titleCase) ? char.ToUpperInvariant(w[0]) + w[1..] : w));
            }

            if (!m.Groups["art"].Success)
            {
                return said + next;
            }

            // The article goes with the name now said: "an" before a vowel, "a" before the rest, with the book's capital.
            var art = m.Groups["art"].Value;
            var an = "aeiou".Contains(char.ToLowerInvariant(said[0]));
            return (char.IsUpper(art[0]) ? (an ? "An" : "A") : (an ? "an" : "a")) + " " + said + next;
        });

        foreach (var c in list)
        {
            foreach (var f in c.Features)
            {
                titleCase = false;
                f.Parts = f.Parts.Select(p => new LabelledText(p.Label, Say(p.Text))).ToList();
                // The ability's name and the Strike riders that name it say the creature by its shipped name too, so a rider still resolves to its ability.
                titleCase = true;
                f.Name = Say(f.Name);
            }

            titleCase = false;
            if (c.Creature != null)
            {
                for (var i = 0; i < c.Creature.Riders.Count; i++)
                {
                    c.Creature.Riders[i] = Say(c.Creature.Riders[i]);
                }
            }

            foreach (var list2 in new[] { c.Raw, c.Extracted })
            {
                for (var i = 0; i < list2.Count; i++)
                {
                    if (list2[i].Label is "strikes" or "items")
                    {
                        list2[i] = list2[i] with { Text = Say(list2[i].Text) };
                    }
                }
            }
        }

        return count;
    }

    /// <summary>How many coined words of the last run's creatures' ability texts <see cref="SayOwnCoinedNamesPlainly"/> said by the shipped name (printed by the run).</summary>
    public static int LastOwnNamesSaid { get; private set; }

    public static (int Verified, int Unverified) CheckLevelTable(IReadOnlyList<SpineNode> spine, BlocksResult blocks, IReadOnlyList<ParsedEntry> parsed)
    {
        var creatures = parsed.Where(e => e.Type == "creature" && e.Creature != null).ToList();
        var node = spine.FirstOrDefault(n => n.Depth == 0 && n.Title == "Creatures by Level");
        if (creatures.Count == 0 || node == null)
        {
            return (0, 0);
        }

        // Each column of the table runs on from the one before it, so a column's first rows are under the level the column before it ended on.
        var rows = new List<(string Text, int Level)>();
        var carry = int.MinValue; // no level yet
        foreach (var block in blocks.Blocks.Where(b => b.Page >= node.PageStart && b.Page <= node.PageEnd))
        {
            var left = carry;
            var rights = new List<string>();
            foreach (var raw in block.Lines)
            {
                var line = Regex.Replace(SpanText.Normalize(raw).Trim().Replace("Level –", "Level -", StringComparison.Ordinal), @"^(?:Page\s+)?(?:\d+\s+)?", string.Empty, RegexOptions.CultureInvariant);
                if (Regex.Match(line, @"^Level (?<n>-?\d+)(?: Category)?(?: Page)?\s*(?<rest>.*)$", RegexOptions.CultureInvariant) is { Success: true } heading)
                {
                    left = int.Parse(heading.Groups["n"].Value, System.Globalization.CultureInfo.InvariantCulture);
                    rights.Add(heading.Groups["rest"].Value.Trim());
                    continue;
                }

                var split = Regex.Match(line, @"^(?<a>.*?[^\d\s])\s+\d+(?:\s+(?<b>.*))?$", RegexOptions.CultureInvariant);
                rows.Add((split.Success ? split.Groups["a"].Value : line, left));
                if (split.Success)
                {
                    rights.Add(split.Groups["b"].Value.Trim());
                }
            }

            // The right parts are a column of their own, which runs on from the left parts' column.
            var right = left;
            foreach (var text in rights.Where(t => t.Length > 0))
            {
                if (Regex.Match(text, @"^Level (?<n>-?\d+)", RegexOptions.CultureInvariant) is { Success: true } level)
                {
                    right = int.Parse(level.Groups["n"].Value, System.Globalization.CultureInfo.InvariantCulture);
                    continue;
                }

                rows.Add((text, right));
            }

            carry = right;
        }

        var keys = creatures.SelectMany(c => c.Creature!.TableKeys.Distinct(StringComparer.Ordinal).Select(k => (Key: k, Creature: c))).OrderByDescending(k => k.Key.Length).ToList();
        var found = creatures.ToDictionary(c => c, _ => new List<int>());
        foreach (var (text, level) in rows)
        {
            var lower = text.ToLowerInvariant();
            if (keys.FirstOrDefault(k => lower == k.Key || lower.StartsWith(k.Key + " ", StringComparison.Ordinal)) is { Creature: not null } hit && level != int.MinValue)
            {
                found[hit.Creature].Add(level);
            }
        }

        var wrong = creatures.Where(c => found[c].Count > 0 && !found[c].Contains(c.Creature!.Level)).ToList();
        if (wrong.Count > 0)
        {
            throw new DegreesException($"{wrong.Count} stat block(s) have a level that the level table never gives them (the first: creature {wrong[0].Id}, whose title line says level {wrong[0].Creature!.Level}).");
        }

        var verified = creatures.Count(c => found[c].Contains(c.Creature!.Level));
        LastUnverified = creatures.Where(c => !found[c].Contains(c.Creature!.Level)).Select(c => c.Id).ToList();
        if (creatures.FirstOrDefault(c => c.Approved && !found[c].Contains(c.Creature!.Level)) is { } missing)
        {
            throw new DegreesException($"Creature {missing.Id} (take-list row {missing.RowNumber}) is approved and not in the level table under its level.");
        }

        return (verified, creatures.Count - verified);
    }
}
