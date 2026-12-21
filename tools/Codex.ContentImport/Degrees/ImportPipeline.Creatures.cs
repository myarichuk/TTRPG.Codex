using System.Globalization;
using System.Text;

namespace Codex.ContentImport.Degrees;

/// <summary>
/// What the creature resolution did: the stat blocks, their abilities by band and their Strikes; the language names kept (a shipped language) and filtered out (any other, Q5) and the notes after a
/// languages line's semicolon that were dropped; the spell names that became an id and those that stayed text; and the creatures with and without their own paragraph.
/// </summary>
public sealed record CreatureCounts(int StatBlocks, int Interaction, int Defense, int Offense, int Strikes, int LanguagesKept, int LanguagesFiltered, int LanguageNotes, int SpellsLinked, int SpellsText,
    int WithDescription, int WithoutDescription, int UnapprovedMisses = 0, int BookRefs = 0)
{
    /// <summary>Abilities that name a universal ability and link its <c>creature-ability</c> entry.</summary>
    public int AbilitiesLinked { get; init; }

    /// <summary>Strike riders that name an ability (capitalized or not), all resolved: to a universal ability or to the creature's own ability.</summary>
    public int RidersNamed { get; init; }

    /// <summary>Riders of unapproved creatures that resolve to nothing (an approved creature with one fails the run).</summary>
    public int RidersUnresolved { get; init; }

    /// <summary>Trait keys taken off a creature because a redaction row dropped that trait (a coined kind name).</summary>
    public int TraitsStripped { get; init; }

    /// <summary>Trait keys no glossary of either book defines that a template section of the creature's own row grants: taken off the creature.</summary>
    public int TemplateTraitsStripped { get; init; }

    /// <summary>Paragraphs taken off because they are mostly setting text (see <see cref="ImportPipeline.DropSettingDescriptions"/>).</summary>
    public int SettingDescriptions { get; init; }

    /// <summary>Setting sentences taken out of the paragraphs that keep a description.</summary>
    public int SettingSentencesCut { get; init; }

    public int TableVerified { get; init; }
    public int TableUnverified { get; init; }
    public CreatureNameGate? Names { get; init; }
}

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
    /// leaves the creature's languages (counted as filtered). A trait a drop row removed (one of <paramref name="droppedTraits"/>) is taken off the creature and counted. Any other trait key, or a
    /// spell id, that a row dropped or renamed is a link to nothing: an approved creature fails the run, and one not approved yet is counted, for the review before it is approved. Returns
    /// (languages filtered here, links of unapproved creatures that point at nothing, traits taken off).
    /// </summary>
    /// <param name="droppedTraits">The ids of the run's trait entries that a drop row left out.</param>
    public static (int LanguagesFiltered, int UnapprovedMisses, int TraitsStripped) CheckCreatureLinks(IEnumerable<(ParsedEntry Parsed, FinalEntry Final)> kept, IReadOnlyDictionary<string, List<OtherPackEntry>>? other,
        IReadOnlySet<string>? droppedTraits = null)
    {
        var pairs = kept.ToList();
        LastMisses.Clear();
        var finalById = pairs.Select(p => p.Final).ToDictionary(e => e.Id, StringComparer.Ordinal);
        int filtered = 0, unapproved = 0, stripped = 0, respelled = 0;
        var renamed = pairs.Where(p => p.Parsed.Type == "spell" && p.Parsed.Id != p.Final.Id).ToDictionary(p => p.Parsed.Id, p => p.Final.Id, StringComparer.Ordinal);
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

            // A trait a drop row removed (a kind the setting coined, whose name a row reserves) leaves the creature's trait line and is counted. The creature stays: if the kind is its identity, its name or
            // family says the reserved word, and the pack gate stops it until a row drops the creature. Any other trait that ships nowhere is a link to nothing: an approved creature fails the run.
            var unresolvedTraits = creature.Traits.Where(t => !Ships(t, "trait", "traits") && droppedTraits?.Contains(t) != true).ToList();
            if (unresolvedTraits.Count > 0 && creature.Approved)
            {
                throw new DegreesException($"Creature {creature.Id} has the trait {unresolvedTraits[0]}, which no shipped entry has after redaction and no drop row removed.");
            }

            unapproved += unresolvedTraits.Count;
            LastMisses.AddRange(unresolvedTraits.Select(t => creature.Id + " | trait " + t));
            stripped += creature.Traits.RemoveAll(t => !Ships(t, "trait", "traits") && droppedTraits?.Contains(t) == true);

            // A spell a row renamed (its id is the slug of its new name) is linked by its new id.
            foreach (var old in source.Creature.LinkedSpells.Where(s => renamed.ContainsKey(s)).Distinct(StringComparer.Ordinal).ToList())
            {
                var at = creature.Raw.FindIndex(r => r.Label == "spellcasting");
                creature.Raw[at] = new LabelledText("spellcasting", System.Text.RegularExpressions.Regex.Replace(creature.Raw[at].Text, @"(?<=[\[ ])" + old + @"(?=[,\] ])", renamed[old]));
                source.Creature.LinkedSpells.RemoveAll(s => s == old);
                source.Creature.LinkedSpells.Add(renamed[old]);
                respelled++;
            }

            var missing = source.Creature.LinkedSpells.Where(s => !Ships(s, "spell", "spells")).Select(s => "spell " + s).ToList();
            if (missing.Count > 0 && creature.Approved)
            {
                throw new DegreesException($"Creature {creature.Id} names {missing[0]}, which no shipped entry has after redaction (a row dropped or renamed it).");
            }

            unapproved += missing.Count;
            LastMisses.AddRange(missing.Select(m => creature.Id + " | " + m));
        }

        LastRespelled = respelled;
        return (filtered, unapproved, stripped);
    }

    /// <summary>The ids of the stat blocks the last <see cref="ResolveCreatures"/> found with a trait that is neither a trait of the run nor of the other pack.</summary>
    [ThreadStatic]
    public static List<ParsedEntry>? LastUnknownTraits;

    /// <summary>
    /// After the redaction rows: a stat block with a trait no glossary of either book defines fails the run unless a drop-entry row took it out (it then never ships), and each row's number of such
    /// stat blocks must be the one it pins (<see cref="TakeRow.UnknownTraitsDropped"/>). Returns how many were dropped so.
    /// </summary>
    public static int CheckUnknownTraits(IReadOnlyCollection<string> keptIds, IEnumerable<TakeRow>? rows = null)
    {
        var unknown = LastUnknownTraits ?? new List<ParsedEntry>();
        if (unknown.FirstOrDefault(c => keptIds.Contains(c.Id)) is { } shipped)
        {
            throw new DegreesException($"{unknown.Count(c => keptIds.Contains(c.Id))} stat block(s) have a trait that is neither a trait of this run nor of the other pack (the first: {shipped.Id}).");
        }

        foreach (var row in unknown.GroupBy(c => c.RowNumber))
        {
            if (row.Count() != row.First().Creature!.RowUnknownTraitsDropped)
            {
                throw new DegreesException($"Row {row.Key} drops {row.Count()} stat block(s) with a trait no glossary defines, and its unknownTraitsDropped is {row.First().Creature!.RowUnknownTraitsDropped}: review them, then pin the new number.");
            }
        }

        // A row that pins such stat blocks but drops none fails too (its rows are numbered from 1, as the take stage numbers them).
        var list = rows?.ToList() ?? new List<TakeRow>();
        for (var r = 0; r < list.Count; r++)
        {
            if (list[r].UnknownTraitsDropped > 0 && !unknown.Any(c => c.RowNumber == r + 1))
            {
                throw new DegreesException($"Row {r + 1} drops no stat block with a trait no glossary defines, and its unknownTraitsDropped is {list[r].UnknownTraitsDropped}: review them, then pin the new number.");
            }
        }

        return unknown.Count;
    }

    /// <summary>Spell links the last <see cref="CheckCreatureLinks"/> moved to a renamed spell's new id.</summary>
    public static int LastRespelled { get; private set; }

    /// <summary>Stat blocks with a trait no glossary defines that the last run's drop-entry rows took out (<see cref="CheckUnknownTraits"/>; printed by the run).</summary>
    [ThreadStatic]
    public static int LastUnknownTraitsDropped;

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
        var templateStripped = 0;
        foreach (var c in creatures)
        {
            // A trait no glossary of either book defines, that a template section of the creature's own row and family grants by name ("gains the ... trait"), is the template's mark, not a trait the pack can link: it is taken
            // off and counted. Any other unknown trait still fails the run.
            var stripped = c.Traits.RemoveAll(t => !traits.Contains(t) && TemplateGrants(parsed, c, t));
            c.Creature!.TemplateTraits = stripped;
            templateStripped += stripped;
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
                            c.Creature.SpellValues[sp.Name] = value;
                            return sp.Uses == null && sp.Note == null ? value
                                : "{ spell: " + value + (sp.Uses != null ? ", uses: " + sp.Uses.Value.ToString(CultureInfo.InvariantCulture) : string.Empty) + (sp.Note != null ? ", note: " + EntriesStage.Quote(sp.Note) : string.Empty) + " }";
                        })) + "]");
                        rows.Append("\n          - ").Append(string.Join("\n            ", keys));
                    }
                }

                c.Raw.Add(new LabelledText("spellcasting", rows.ToString()));
            }
        }

        // Universal abilities: an ability whose name is a creature-ability entry's links it. A Strike rider, capitalized or not, that names an ability names the creature's own or a universal one; it must resolve.
        var abilityIds = Ids("creature-ability", "creature-abilities");
        LastRiders.Clear();
        int abilityLinks = 0, ridersNamed = 0, ridersUnresolved = 0;
        var abilityNames = creatures.SelectMany(c => c.Features).Select(f => EntriesStage.Slug(f.Name)).ToHashSet(StringComparer.Ordinal);
        foreach (var c in creatures)
        {
            foreach (var f in c.Features)
            {
                f.Ability = AbilityId(abilityIds, f.Name);
                abilityLinks += f.Ability != null ? 1 : 0;
                // A name a featureNames key gave that is a universal ability's links it only where the row lists that ability (renamedLinks): a rename that lands on one by chance fails.
                if (f.BookName != null && f.Ability != null && !c.Creature!.RowRenamedLinks.Contains(f.Ability))
                {
                    throw new DegreesException($"Creature {c.Id}: an ability a featureNames key renamed links the universal ability {f.Ability}, which the row's renamedLinks does not list: check the ability is that one, then list it (or rename it otherwise).");
                }
            }

            var own = c.Features.Select(f => EntriesStage.Slug(f.Name)).ToHashSet(StringComparer.Ordinal);
            // A rider that gives two abilities as alternatives ("A or B") is two riders: each must resolve on its own.
            foreach (var rider in c.Creature!.Riders.Where(r => r.Length > 0).SelectMany(r => r.Split(" or ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)))
            {
                // A rider may give the ability's number after its name (a distance it pushes, say).
                var bare = System.Text.RegularExpressions.Regex.Replace(rider, @"\s+\d+(?:\s+feet)?$", string.Empty);
                if (own.Contains(EntriesStage.Slug(bare)) || AbilityId(abilityIds, bare) != null)
                {
                    ridersNamed++;
                    continue;
                }

                // A lowercase rider that names no ability of any creature (an item the creature carries, a condition, extra damage) stays text. A capitalized rider, or a lowercase one that is
                // some creature's ability name, names an ability: it must resolve to this creature's own or a universal one.
                if (!char.IsUpper(rider[0]) && !abilityNames.Contains(EntriesStage.Slug(bare)))
                {
                    continue;
                }

                ridersNamed++;
                if (c.Approved)
                {
                    throw new DegreesException($"Creature {c.Id}: a Strike rider names an ability that is neither its own nor a universal ability.");
                }

                ridersUnresolved++;
                LastRiders.Add(c.Id + " | rider " + rider);
            }
        }

        // The stat blocks with such a trait fail the run once the redaction rows have run (CheckUnknownTraits): only a creature a drop-entry row takes out (a coined people's creature whose trait no
        // glossary defines) never ships, so its trait is never linked.
        LastUnknownTraits = creatures.Where(c => unknownTraits.Contains(c.Id)).ToList();

        // The book references each row's stat blocks lost must be the number the row pins (see EntriesStage.BookRef).
        foreach (var row in creatures.GroupBy(c => c.RowNumber))
        {
            var refs = row.Sum(c => c.Creature!.BookRefs);
            var pinned = row.First().Creature!.RowBookRefs;
            if (refs != pinned)
            {
                throw new DegreesException($"The stat blocks of row {row.Key} lost {refs} book reference(s), and the row's bookRefs is {pinned}: review what the pattern takes, then pin the new number.");
            }

            // So must the trait keys its templates grant and its creatures lose.
            var granted = row.Sum(c => c.Creature!.TemplateTraits);
            if (granted != row.First().Creature!.RowTemplateTraits)
            {
                throw new DegreesException($"The stat blocks of row {row.Key} lost {granted} trait key(s) a template grants, and the row's templateTraits is {row.First().Creature!.RowTemplateTraits}: review them, then pin the new number.");
            }

            // And the spell groups with no rank its stat blocks joined to the group before, and the sections with no ability list its ranges read past.
            var joined = row.Sum(c => c.Creature!.SpellGroupsJoined);
            if (joined != row.First().Creature!.RowSpellGroupsJoined)
            {
                throw new DegreesException($"The stat blocks of row {row.Key} read {joined} spell group(s) with no rank as meant (joined to the group before, or a first group kept with no rank), and the row's spellGroupsJoined is {row.First().Creature!.RowSpellGroupsJoined}: review them, then pin the new number.");
            }

            // Each listed hash must name exactly one heading: two headings that share a listed hash, with another listed hash naming none, fail all the same.
            var hashes = row.SelectMany(c => c.Creature!.TemplateHashesUsed).ToList();
            var listed = hashes.Distinct(StringComparer.OrdinalIgnoreCase).Count();
            if (listed != row.First().Creature!.RowTemplateHeadings || hashes.Count != listed)
            {
                throw new DegreesException($"The ranges of row {row.Key} read {listed} heading(s) of its templateHeadings as templates, and the row lists {row.First().Creature!.RowTemplateHeadings}: each listed hash must name a heading whose text opens with an ability list.");
            }

            var listless = row.Sum(c => c.Creature!.ListlessSections);
            if (listless != row.First().Creature!.RowListlessSections)
            {
                throw new DegreesException($"The ranges of row {row.Key} read past {listless} heading(s) with text but no title line and no ability list, and the row's listlessSections is {row.First().Creature!.RowListlessSections}: review them, then pin the new number.");
            }
        }

        var abilities = creatures.SelectMany(c => c.Features).ToList();
        var strikes = creatures.Sum(c => c.Raw.Where(r => r.Label == "strikes").Sum(r => r.Text.Split("\n      - ", StringSplitOptions.RemoveEmptyEntries).Length));
        var described = creatures.Count(c => c.Paragraphs.Count > 0);
        return new CreatureCounts(creatures.Count, abilities.Count(a => a.Band == "interaction"), abilities.Count(a => a.Band == "defense"), abilities.Count(a => a.Band == "offense"), strikes,
            kept, filtered, notes, linked, text, described, creatures.Count - described, BookRefs: creatures.Sum(c => c.Creature!.BookRefs))
        {
            AbilitiesLinked = abilityLinks,
            RidersNamed = ridersNamed,
            RidersUnresolved = ridersUnresolved,
            TemplateTraitsStripped = templateStripped,
        };
    }

    /// <summary>
    /// Whether a template section of the row (a rule entry a stat-block row read from one) grants the trait: within one sentence its text says the creature gains it, alone or in a list
    /// ("gains the ... trait", "gains the ..., ... and ... traits").
    /// </summary>
    private static bool TemplateGrants(List<ParsedEntry> parsed, ParsedEntry creature, string trait)
    {
        var family = creature.Extracted.FirstOrDefault(x => x.Label == "family")?.Text;
        return family != null && parsed.Any(e => e.Template && e.RowNumber == creature.RowNumber && string.Equals(e.TemplateFamily?.Trim(), family.Trim(), StringComparison.OrdinalIgnoreCase)
            && GrantedTraits(e.Render()).Contains(trait));
    }

    /// <summary>
    /// The trait keys a template's text grants: the words of each "gains the X trait" / "gains the X, Y and Z traits" list, the list right after "the" and nothing else of the sentence.
    /// </summary>
    public static HashSet<string> GrantedTraits(string text) =>
        System.Text.RegularExpressions.Regex.Matches(text, @"\bgains?\s+the\s+(?<list>[a-z][a-z-]*(?:(?:,\s*(?:and\s+)?|\s+and\s+)[a-z][a-z-]*)*)\s+traits?\b",
                System.Text.RegularExpressions.RegexOptions.CultureInvariant)
            .SelectMany(m => System.Text.RegularExpressions.Regex.Split(m.Groups["list"].Value, @",\s*(?:and\s+)?|\s+and\s+"))
            .Select(w => w.Trim()).Where(w => w.Length > 0).ToHashSet(StringComparer.Ordinal);


    /// <summary>
    /// A <c>featureNames</c> key may name an ability as it reads once the creature's coined name is said by its shipped name (see <see cref="SayOwnCoinedNamesPlainly"/>), which is the name
    /// the reviewer's aid lists: such an ability is renamed here, after that step, and the Strike riders that name it with it.
    /// </summary>
    public static void RenameSaidAbilities(IEnumerable<ParsedEntry> parsed, IEnumerable<TakeRow> rows)
    {
        var names = rows.Where(r => r.FeatureNames.Count > 0).GroupBy(r => r.Chapter, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().FeatureNames, StringComparer.Ordinal);
        foreach (var entry in parsed.Where(e => e.Type == "creature" && names.ContainsKey(e.Chapter)))
        {
            var renamed = entry.Features.Where(f => f.BookName == null).Select(f => EntriesStage.RenamedAbility(f, names[entry.Chapter])).Where(f => f.BookName != null).ToList();
            if (renamed.Count == 0)
            {
                continue;
            }

            for (var i = 0; i < entry.Raw.Count; i++)
            {
                if (entry.Raw[i].Label == "strikes")
                {
                    var strikes = new System.Text.StringBuilder(entry.Raw[i].Text);
                    EntriesStage.RenameRiders(strikes, renamed, entry.Creature?.Riders);
                    entry.Raw[i] = entry.Raw[i] with { Text = strikes.ToString() };
                }
            }
        }
    }

    /// <summary>
    /// Writes a redaction row's change to a creature's spell note (<see cref="ParsedEntry.SpellNoteField"/>) into its spellcasting rows, which were written before redaction: the note says the row's
    /// text, or the spell has no note when a row cut all of it.
    /// </summary>
    internal static void RewriteSpellNotes(ParsedEntry source, FinalEntry entry, IReadOnlyDictionary<string, string> fields)
    {
        var at = entry.Raw.FindIndex(r => r.Label == "spellcasting");
        if (at < 0 || source.Creature == null)
        {
            return;
        }

        var text = entry.Raw[at].Text;
        foreach (var spell in source.Creature.Spellcasting.SelectMany(s => s.Ranks).SelectMany(r => r.Spells).Where(s => s.Note != null).DistinctBy(s => s.Name))
        {
            var now = fields[ParsedEntry.SpellNoteField(spell.Name)];
            if (now == SpanText.Normalize(spell.Note!))
            {
                continue;
            }

            // Only the named spell's own items change: another spell with the same note keeps it.
            var value = source.Creature.SpellValues.GetValueOrDefault(spell.Name) ?? EntriesStage.Quote(spell.Name);
            var item = new System.Text.RegularExpressions.Regex(@"\{ spell: " + System.Text.RegularExpressions.Regex.Escape(value) + @"(?<uses>, uses: \d+)?, note: "
                + System.Text.RegularExpressions.Regex.Escape(EntriesStage.Quote(spell.Note!)) + @" \}", System.Text.RegularExpressions.RegexOptions.CultureInvariant);
            if (!item.IsMatch(text))
            {
                throw new DegreesException($"Creature {source.Id}: a redaction row changed a spell's note that its spellcasting rows do not say.");
            }

            text = item.Replace(text, m => now.Length == 0 && !m.Groups["uses"].Success ? value
                : "{ spell: " + value + m.Groups["uses"].Value + (now.Length == 0 ? string.Empty : ", note: " + EntriesStage.Quote(now)) + " }");
        }

        entry.Raw[at] = new LabelledText("spellcasting", text);
    }

    /// <summary>
    /// Writes a redaction row's change to the subject of a creature's Lore skill (<see cref="ParsedEntry.LoreField"/>) into its skill rows, which were written before redaction: the skill's key says the
    /// row's subject, or the skill is left out when a row cut all of it (a setting's coined name, say).
    /// </summary>
    internal static void RewriteLoreSkills(ParsedEntry source, FinalEntry entry, IReadOnlyDictionary<string, string> fields)
    {
        var at = entry.Raw.FindIndex(r => r.Label == "printedSkills");
        if (at < 0 || source.Creature == null)
        {
            return;
        }

        var text = entry.Raw[at].Text;
        for (var i = 0; i < source.Creature.LoreSubjects.Count; i++)
        {
            var subject = source.Creature.LoreSubjects[i];
            var now = fields[ParsedEntry.LoreField(i)];
            if (now == SpanText.Normalize(subject))
            {
                continue;
            }

            var row = new System.Text.RegularExpressions.Regex(@"\n      - \{ skill: " + System.Text.RegularExpressions.Regex.Escape(EntriesStage.Quote("lore:" + EntriesStage.Slug(subject))) + @"(?<rest>[^\n]*) \}",
                System.Text.RegularExpressions.RegexOptions.CultureInvariant);
            if (!row.IsMatch(text))
            {
                throw new DegreesException($"Creature {source.Id}: a redaction row changed a Lore skill's subject that its skill rows do not say.");
            }

            text = row.Replace(text, m => now.Length == 0 ? string.Empty : "\n      - { skill: " + EntriesStage.Quote("lore:" + EntriesStage.Slug(now)) + m.Groups["rest"].Value + " }");
        }

        if (text.Length == 0)
        {
            entry.Raw.RemoveAt(at);
            return;
        }

        entry.Raw[at] = new LabelledText("printedSkills", text);
    }

    /// <summary>The links of unapproved creatures the last <see cref="CheckCreatureLinks"/> and <see cref="ResolveCreatures"/> found pointing at nothing (for the work-folder aid).</summary>
    public static readonly List<string> LastMisses = new();

    /// <summary>The riders of unapproved creatures the last <see cref="ResolveCreatures"/> could not resolve (for the work-folder aid).</summary>
    public static readonly List<string> LastRiders = new();

    /// <summary>The suffix a creature ability's id takes when its name's slug is the id of an entry of another type.</summary>
    public const string CreatureAbilityIdSuffix = "-creature-ability";

    /// <summary>
    /// The <c>creature-ability</c> id an ability's name or a rider names: its slug (or the slug with the type's suffix), else the one entry whose heading lists several forms ("A, B or C") with this one
    /// among them; else null.
    /// </summary>
    public static string? AbilityId(HashSet<string> abilityIds, string name)
    {
        var slug = EntriesStage.Slug(name);
        if (IdOf(abilityIds, slug, CreatureAbilityIdSuffix) is { } id)
        {
            return id;
        }

        var forms = abilityIds.Where(a => a.Contains("-or-", StringComparison.Ordinal) && ("-" + a + "-").Contains("-" + slug + "-", StringComparison.Ordinal)).ToList();
        return forms.Count == 1 && slug.Contains('-', StringComparison.Ordinal) ? forms[0] : null;
    }
}
