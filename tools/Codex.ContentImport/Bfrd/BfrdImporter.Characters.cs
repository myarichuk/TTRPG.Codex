using System.Text.RegularExpressions;
using Codex.ContentImport.Pdf;
using Codex.Plugin.Abstractions;

namespace Codex.ContentImport.Bfrd;

/// <summary>What a character is made of: classes and subclasses, lineages, heritages, backgrounds, talents and improvements.</summary>
public sealed partial class BfrdImporter
{
    private static bool IsFeatureHeading(TextLine line) =>
        !line.IsBody && !line.IsSidebar && !line.IsTable && (line.Is("SegoeUI-Semibold", 9) || line.Is("SegoeUI-Bold", 9) || line.Is("SegoeUI-Semibold", 10.6) || line.Is("SegoeUI-Bold", 10.6) || line.Is("SegoeUI-Semibold", 10) || line.Is("SegoeUI-Semibold", 12));

    /// <summary>
    /// The features that let a character learn more and more of a list, by the heading of that list: what one is called, and the column of the
    /// progression table with their number. Without a column the list stands inside the feature, and the feature's name has the number: "Metamagic (3)".
    /// </summary>
    private static readonly Dictionary<string, (string Kind, string? Column)> Learned = new()
    {
        ["ELDRITCH INVOCATIONS"] = ("Eldritch Invocation", "INVOCATIONS KNOWN"),
        ["AUGMENT EFFECTS"] = ("Augment Effect", "AUGMENT EFFECTS KNOWN"),
        ["STRATAGEMS"] = ("Stratagem", "STRATAGEMS KNOWN"),
        ["METAMAGIC"] = ("Metamagic", null),
        ["SPIRIT BINDING"] = ("Witch Implement", null)
    };

    /// <summary>The features the player chooses one part of, each part a bullet or a paragraph that starts with its name.</summary>
    private static readonly string[] Choices = ["HEROIC BOON", "EPIC BOON", "MANIFESTATION OF FAITH", "BORN LEADER", "PACT BOON"];

    /// <summary>A feature of a class: "4th, 8th, 12th, 16th, and 19th-Level Wizard Feature" under its heading, then its text.</summary>
    private sealed record Feature(string Name, List<int> Levels, string Text);

    /// <summary>A heading inside a feature.</summary>
    private static bool IsPartHeading(TextLine line) => line.Is("SegoeUI-Semibold", 9.4) || line.Is("SegoeUI-Bold", 9.4);

    private const int FirstClassPage = 8, LastClassPage = 77;

    private static IEnumerable<ContentEntry> ReadClass(BfrdText text, string name, IReadOnlyDictionary<string, string> skills)
    {
        // A class goes from its title to the next one.
        var upper = name.ToUpperInvariant();
        static bool IsTitle(TextLine line) => line.Is("ModestoCondensed-Light", 22);
        var lines = text.Lines(FirstClassPage, LastClassPage).SkipWhile(l => !(IsTitle(l) && l.Text == upper)).ToList();
        if (lines.Count == 0) throw new PdfImportException($"No class \"{name}\".");

        lines = [.. lines.Take(1), .. lines.Skip(1).TakeWhile(l => !IsTitle(l))];
        var progression = text.Progression($"{upper} PROGRESSION", lines[0].Page, lines[0].Page + 2);

        // ---- The basics ----
        var sections = Sections(lines, ClassHeadings(lines).Contains);
        var basics = new Dictionary<string, string>();
        foreach (var block in sections.Where(s => s.Heading is "HIT POINTS" or "PROFICIENCIES").SelectMany(s => BfrdText.Blocks(s.Lines)))
        {
            // Some classes don't indent the second line of a fact.
            if (Labelled(block) is { } fact) basics.Add(fact.Label, fact.Text);
            else if (basics.Count > 0) basics[basics.Keys.Last()] += $" {block}";
            else throw new PdfImportException($"{name}: \"{block}\" has no label.");
        }

        var choices = SkillChoice(basics["Skills"], "class-skills", skills);
        var properties = new Dictionary<string, object>
        {
            ["hitDie"] = Regex.Match(basics["Hit Dice"], @"^1(d\d+) per").Groups[1].Value,
            ["savingThrows"] = Names(basics["Saves"]).ToList<object>(),
            ["armorProficiencies"] = Proficiencies(basics["Armor"]),
            ["weaponProficiencies"] = Proficiencies(basics["Weapons"]),
            ["skillChoices"] = basics["Skills"],
            ["startingEquipment"] = BfrdText.Join(BfrdText.Blocks(sections.Single(s => s.Heading == "STARTING EQUIPMENT").Lines).Where(b => b.StartsWith("- ", StringComparison.Ordinal)).ToList()).Replace("*", ""),
            ["adds"] = choices
        };

        // ---- The features, in the order and under the names of the progression table ----
        var firstSubclass = sections.FindIndex(IsSubclass);
        if (firstSubclass < 0) throw new PdfImportException($"{name} has no subclass.");

        // ---- What a feature lets the player learn ----
        var learned = sections.FindIndex(s => Learned.TryGetValue(s.Heading, out var list) && (list.Column == null || ReadFeature(s) == null));
        var learnable = new List<(string Heading, List<TextLine> Lines)>();
        if (learned >= 0)
        {
            var (heading, own) = sections[learned];
            if (own.FindIndex(IsPartHeading) is >= 0 and var first)
            {
                learnable = Sections(own, IsPartHeading);
                own.RemoveRange(first, own.Count - first);
            }

            if (Learned[heading].Column != null)
            {
                // The list has a section of its own. How it works stands on top, and belongs to the feature that gives it.
                learnable.AddRange(sections.Take(firstSubclass).Skip(learned + 1));
                sections.First(s => ReadFeature(s) != null && heading.StartsWith(s.Heading, StringComparison.Ordinal)).Lines.AddRange(own);
            }
        }

        var (_, table) = BfrdText.Table(progression);
        var column = table[0].IndexOf("FEATURES");
        var (rows, levels) = FeatureRows(name, sections.Take(firstSubclass).Except(learnable), table.Skip(1).Select((row, i) => (i + 1, row[column])), $"{name} Subclass");
        properties["features"] = rows;

        // ---- What the table counts ----
        if (table[0].FindIndex(h => h.EndsWith("1ST", StringComparison.Ordinal)) is >= 0 and var slots)
        {
            var cantrips = table[0].IndexOf("CANTRIPS KNOWN");
            var rituals = table[0].IndexOf("RITUALS KNOWN");
            properties["spellcasting"] = table.Skip(1).Select((row, i) =>
            {
                var bySpellLevel = row.Skip(slots).TakeWhile(c => c != "—").ToList();
                var spells = new Dictionary<string, object> { ["level"] = (long)i + 1 };
                foreach (var (key, at) in new[] { ("cantrips", cantrips), ("rituals", rituals) }.Where(c => c.Item2 >= 0)) spells[key] = Count(row[at]);
                spells["maxSpellLevel"] = (long)bySpellLevel.Count;
                spells["slots"] = string.Join('/', bySpellLevel);
                return (object)spells;
            }).ToList();
        }

        if (learned >= 0)
        {
            var at = Learned[sections[learned].Heading].Column is { } header ? table[0].IndexOf(header) : -1;
            var known = 0L;
            properties["optionSlots"] = table.Skip(1).Select(object (row, i) =>
            {
                if (at >= 0) known = Count(row[at]);
                else if (Regex.Match(row[column], $@"{sections[learned].Heading}(?: \((\d+)\))?", RegexOptions.IgnoreCase) is { Success: true } title) known = title.Groups[1].Success ? Number(title.Groups[1].Value) : 2;
                return new Dictionary<string, object> { ["level"] = (long)i + 1, ["slots"] = known };
            }).ToList();
        }

        properties["improvementSlots"] = Enumerable.Range(1, 20).Select(object (level) => new Dictionary<string, object> { ["level"] = (long)level, ["slots"] = (long)levels["Improvement"].Count(l => l <= level) }).ToList();

        var facts = new[] { "Hit Dice", "Hit Points at 1st Level", "Hit Points at Higher Levels", "Saves", "Skills", "Armor", "Weapons", "Tools" };
        yield return Entry("class", name, string.Join("\n\n", facts.Select(f => $"**{f}:** {basics[f]}")) + Progression(name, table), properties);

        foreach (var (heading, own) in learnable)
        {
            var words = BfrdText.Join(BfrdText.Blocks(own));
            var option = new Dictionary<string, object> { ["class"] = Slug(name), ["kind"] = Learned[sections[learned].Heading].Kind };
            if (Regex.Match(words, @"^\*Prerequisite: (\d+)") is { Success: true } level) option["minLevel"] = Number(level.Groups[1].Value);
            if (words.Contains("invocation multiple times", StringComparison.Ordinal)) option["repeatable"] = true;
            yield return Entry("class-option", heading == heading.ToUpperInvariant() ? BfrdText.TitleCase(heading) : heading, words, option);
        }

        // ---- The subclasses ----
        for (var start = firstSubclass; start >= 0; start = sections.FindIndex(start + 1, IsSubclass))
        {
            // "WEAPON MASTER SUBCLASS", or "THEURGE SUBCLASS: CONDUIT".
            var subclass = BfrdText.TitleCase(sections[start].Heading.Replace($"{upper} SUBCLASS: ", "").Replace(" SUBCLASS", ""));
            var own = sections[start].Lines;
            var byLevel = BfrdText.Table(own.Where(l => l.IsTable).ToList()).Rows.Skip(1).Select(r => (int.Parse(Regex.Match(r[0], @"^\d+").Value), r[1]));
            yield return Entry("subclass", subclass, BfrdText.Join(BfrdText.Blocks(own.Where(l => !l.IsTable).ToList())), new Dictionary<string, object>
            {
                ["class"] = Slug(name),
                ["features"] = FeatureRows(subclass, sections.Skip(start + 1).TakeWhile(s => !IsSubclass(s)), byLevel, null).Rows
            });
        }
    }

    private static long Count(string cell) => cell == "—" ? 0 : Number(cell);

    /// <summary>The columns of the progression table that the features speak of ("as shown in the Rage Damage column"), without what the entry has as data.</summary>
    private static string Progression(string name, List<List<string>> table)
    {
        var columns = Enumerable.Range(0, table[0].Count).Where(c => !Regex.IsMatch(table[0][c], "^(PB|FEATURES|CANTRIPS KNOWN|RITUALS KNOWN|.*[1-9](ST|ND|RD|TH))$")).ToList();
        if (columns.Count < 2) return string.Empty;

        string Line(IEnumerable<string> cells) => $"| {string.Join(" | ", cells)} |";
        var rows = table.Select((row, i) => Line(columns.Select(c => i == 0 ? BfrdText.TitleCase(row[c]) : row[c]))).ToList();
        rows.Insert(1, Line(columns.Select(_ => "---")));
        return $"\n\n**{name} Progression**\n\n{string.Join('\n', rows)}";
    }

    /// <summary>The features under the names and at the levels that the table gives them, and the levels of each. The text and the table have to agree.</summary>
    private static (List<object> Rows, Dictionary<string, List<int>> Levels) FeatureRows(string name, IEnumerable<(string Heading, List<TextLine> Lines)> sections, IEnumerable<(int Level, string Titles)> table, string? subclassFeature)
    {
        var features = sections.Select(ReadFeature).OfType<Feature>().ToList();
        var rows = new List<object>();
        var printed = new Dictionary<string, (string First, List<int> Levels)>(StringComparer.OrdinalIgnoreCase);
        var parts = new HashSet<(string, int)>();
        foreach (var (level, title) in table.SelectMany(r => Regex.Split(r.Titles.Replace('\'', '’'), @",\s*(?![^(]*\))").Where(t => t.Length > 0).Select(t => (r.Level, t))))
        {
            var key = title == "Subclass Feature" ? subclassFeature! : Regex.Replace(title, @"\s*\(.*\)$", "");
            var feature = features.SingleOrDefault(f => f.Name.Equals(key, StringComparison.OrdinalIgnoreCase));
            if (feature == null && features.Find(f => f.Name.Equals(key.Split(':')[0], StringComparison.OrdinalIgnoreCase) || f.Text.Contains($"**{key}**", StringComparison.OrdinalIgnoreCase)) is { } around)
            {
                // "Channel Divinity: Turn the Profane" is a part of the feature, which the table names instead of the feature or beside it.
                key = around.Name;
                parts.Add((key, level));
                feature = around;
            }

            if (feature == null) throw new PdfImportException($"{name}: level {level} has \"{title}\", which has no text.");

            if (printed.TryGetValue(key, out var seen))
            {
                // Every subclass has its own text for these, and the sheet counts the improvements.
                seen.Levels.Add(level);
                if (title is not ("Subclass Feature" or "Improvement")) rows.Add(FeatureRow(title, level, $"See {seen.First}."));
                continue;
            }

            printed[key] = (title, [level]);
            var row = FeatureRow(title, level, feature.Text);
            Choose(row);
            if (GrantedSpells(feature.Text) is { Count: > 0 } spells) row["adds"] = spells;
            rows.Add(row);
        }

        foreach (var feature in features)
        {
            if (!printed.TryGetValue(feature.Name, out var row)) throw new PdfImportException($"{name}: \"{feature.Name}\" is not in its table.");

            // The text names either every level or only the first, and not the ones at which a part of it grows.
            if (!row.Levels.Distinct().Where(l => feature.Levels.Contains(l) || !parts.Contains((feature.Name, l))).SequenceEqual(feature.Levels) && (feature.Levels.Count > 1 || feature.Levels[0] != row.Levels[0])) throw new PdfImportException($"{name}: the text and the table give \"{feature.Name}\" at different levels: {string.Join(", ", feature.Levels)}, and {string.Join(", ", row.Levels)}.");
        }

        return (rows, printed.ToDictionary(p => p.Key, p => p.Value.Levels, StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>Turns the parts of a feature the player chooses one of into its options.</summary>
    private static void Choose(Dictionary<string, object> row)
    {
        var name = (string)row["name"];
        if (!Choices.Contains(name.ToUpperInvariant())) return;

        var blocks = ((string)row["description"]).Split("\n\n").SelectMany(b => b.StartsWith("- ", StringComparison.Ordinal) ? b.Split('\n') : [b]).ToList();
        var start = new Regex(blocks.Exists(b => b.StartsWith("**", StringComparison.Ordinal)) ? @"^\*\*([^*]+?)\.?\*\*\.?\s*" : @"^- (?:\*\*)?([^*.]+)(?:\.\*\*|\*\*\.|\.)\s+");
        if (blocks.Count(b => start.IsMatch(b)) < 2) return;

        var options = new List<(string Name, List<string> Text)>();
        foreach (var block in blocks.SkipWhile(b => !start.IsMatch(b)))
        {
            var match = start.Match(block);
            if (match.Success) options.Add((match.Groups[1].Value, []));
            if (block.Length > match.Length) options[^1].Text.Add(block[match.Length..]);
        }

        row["description"] = BfrdText.Join(blocks.TakeWhile(b => !start.IsMatch(b)).ToList());
        row["choose"] = new Dictionary<string, object> { ["id"] = Slug(name), ["count"] = 1L };
        row["options"] = options.Select(object (o) => Row(o.Name, BfrdText.Join(o.Text))).ToList();
    }

    /// <summary>The spells of a subclass, from the table in its feature: "| 3rd | bless, cure wounds |". A spell with an asterisk is not in the document.</summary>
    private static List<object> GrantedSpells(string text) =>
        Regex.Matches(text, @"(?<=\| \w+ Level \| Spells \|\n\|---\|---\|\n(?:.+\n)*)\| (\d+)\w\w \| (.+) \|").Select(object (row) => new Dictionary<string, object>
        {
            ["to"] = "grantedSpells",
            ["entries"] = row.Groups[2].Value.Split(", ").Where(n => !n.EndsWith('*') && n != "dragon ancestor spell").Select(object (n) => Slug(n)).ToList(),
            ["level"] = Number(row.Groups[1].Value)
        }).ToList();

    /// <summary>The headings that start something of a class. Any other one, such as "TENETS OF DEVOTION", is a part of what stands above it.</summary>
    private static HashSet<TextLine> ClassHeadings(List<TextLine> lines)
    {
        var headings = new HashSet<TextLine>(ReferenceEqualityComparer.Instance);
        var learned = false;
        for (var i = 0; i < lines.Count; i++)
        {
            if (!IsFeatureHeading(lines[i]) || BfrdText.IsSidebarHeading(lines, i)) continue;

            var (levels, _) = LevelLine(lines.Skip(i + 1).Take(2).ToList());
            var subclass = levels == null && Regex.IsMatch(lines[i].Text, SubclassHeading);
            learned = !subclass && (learned || (levels == null && Learned.ContainsKey(lines[i].Text)));
            if (levels != null || subclass || learned || lines[i].Text is "CLASS FEATURES" or "HIT POINTS" or "PROFICIENCIES" or "STARTING EQUIPMENT") headings.Add(lines[i]);
        }

        return headings;
    }

    private const string SubclassHeading = " SUBCLASS(?:$|: )";

    /// <summary>The levels of a feature, and the lines that name them: "4th, 8th, 12th, 16th, and 19th-Level Wizard Feature" may wrap, and is not always in italics.</summary>
    private static (List<int>? Levels, int Lines) LevelLine(List<TextLine> lines)
    {
        for (var count = 1; count <= Math.Min(2, lines.Count); count++)
        {
            if (Regex.Match(string.Join(' ', lines.Take(count).Select(l => l.Text)), @"^(\d.+)-Level .+ Feature$") is { Success: true } match) return (Regex.Matches(match.Groups[1].Value, @"\d+").Select(m => int.Parse(m.Value)).ToList(), count);
        }

        return (null, 0);
    }

    /// <summary>"WEAPON MASTER SUBCLASS" starts a subclass; "FIGHTER SUBCLASS" is the feature that offers them, and has a level line.</summary>
    private static bool IsSubclass((string Heading, List<TextLine> Lines) section) => Regex.IsMatch(section.Heading, SubclassHeading) && ReadFeature(section) == null;

    private static Feature? ReadFeature((string Heading, List<TextLine> Lines) section)
    {
        var (levels, count) = LevelLine(section.Lines);
        return levels == null ? null : new Feature(section.Heading, levels, BfrdText.Join(BfrdText.Blocks(section.Lines.Skip(count).ToList())));
    }

    private static Dictionary<string, object> FeatureRow(string name, int level, string text) => new() { ["name"] = name, ["level"] = (long)level, ["description"] = text };

    private static List<object> Proficiencies(string text) => text == "None" ? [] : Names(text).Select(object (n) => char.ToUpperInvariant(n[0]) + n[1..]).ToList();

    // ---- Lineages and heritages ----

    private static IEnumerable<ContentEntry> ReadOrigins(IReadOnlyList<TextLine> lines, string suffix, string type)
    {
        // The chapter's title runs over the gutter, so its last letters stand on top of the second column.
        var sections = Sections(lines.Where(l => !l.Font.StartsWith("ModestoCondensed", StringComparison.Ordinal)).ToList(), l => l.Is("SegoeUI-Semibold", 10.6) || l.Is("SegoeUI-Bold", 10.6));
        foreach (var section in sections.Where(s => s.Heading.EndsWith(suffix, StringComparison.Ordinal)))
        {
            var name = BfrdText.TitleCase(section.Heading[..^suffix.Length]);

            // Paragraphs without a label go on with the trait above them.
            var traits = new List<(string Name, List<string> Text)>();
            foreach (var block in BfrdText.Blocks(section.Lines))
            {
                if (Labelled(block, '.') is { } trait && !block.StartsWith("- ", StringComparison.Ordinal)) traits.Add((trait.Label, [trait.Text]));
                else if (traits.Count > 0) traits[^1].Text.Add(block);
            }

            string? Fact(string label) => traits.Where(t => t.Name == label).Select(t => BfrdText.Join(t.Text)).SingleOrDefault();
            var properties = new Dictionary<string, object>();
            if (Fact("Size") is { } size) properties["size"] = Regex.Match(size, @"^Your size is (\w+)").Groups[1].Value;
            if (Fact("Speed") is { } speed) properties["speed"] = Number(Regex.Match(speed, @"(\d+) feet").Groups[1].Value);
            if (Fact("Darkvision") is { } sight) properties["darkvision"] = Number(Regex.Match(sight, @"(\d+) feet").Groups[1].Value);
            properties["traits"] = traits.Where(t => t.Name is not ("Age" or "Size" or "Speed" or "Darkvision")).Select(object (t) => Trait(t.Name, t.Text)).ToList();
            yield return Entry(type, name, string.Join("\n\n", traits.Select(t => $"**{t.Name}.** {BfrdText.Join(t.Text)}")), properties);
        }
    }

    /// <summary>A trait; "- **Avian.** …" under it is one of the traits it lets the player choose from.</summary>
    private static Dictionary<string, object> Trait(string name, List<string> text)
    {
        var options = text.Where(t => t.StartsWith("- **", StringComparison.Ordinal)).Select(t => Labelled(t, '.') ?? throw new PdfImportException($"{name}: the option \"{t}\" has no name.")).Select(object (o) => Row(o.Label, o.Text)).ToList();
        var row = Row(name, BfrdText.Join(options.Count == 0 ? text : text.Where(t => !t.StartsWith("- **", StringComparison.Ordinal)).ToList()));
        if (options.Count > 0) row["options"] = options;
        return row;
    }

    // ---- Backgrounds and talents ----

    private static IEnumerable<ContentEntry> ReadBackgrounds(IReadOnlyList<TextLine> lines, IReadOnlyDictionary<string, string> skills)
    {
        foreach (var (heading, own) in Sections(lines.SkipWhile(l => !l.Is("SegoeUI-Semibold", 12)).Where(l => !l.Is("ModestoCondensed-Bold", 40)).TakeWhile(l => !l.Font.StartsWith("ModestoCondensed", StringComparison.Ordinal)).ToList(), l => l.Is("SegoeUI-Semibold", 12)))
        {
            var facts = BfrdText.Blocks(own.TakeWhile(l => l.Text != "TALENT").ToList());
            var talent = BfrdText.Join(BfrdText.Blocks(own.SkipWhile(l => l.Text != "TALENT").Skip(1).ToList()));
            var byLabel = facts.Select(f => Labelled(f)!.Value).ToDictionary(f => f.Label, f => f.Text);
            var offered = Regex.Match(talent, @"represent your experience: (.+)\.$");
            if (!offered.Success) throw new PdfImportException($"{heading}: no list of talents in \"{talent}\".");
            yield return Entry("background", BfrdText.TitleCase(heading), $"{BfrdText.Join(facts)}\n\n**Talent.** {talent}", new Dictionary<string, object>
            {
                ["skillChoices"] = byLabel["Skill Proficiencies"],
                ["additionalProficiencies"] = byLabel["Additional Proficiencies"],
                ["equipment"] = byLabel["Equipment"],
                ["talents"] = Names(offered.Groups[1].Value).Select(object (n) => Slug(n)).ToList(),
                ["adds"] = SkillChoice(byLabel["Skill Proficiencies"], "background-skills", skills)
            });
        }
    }

    private static IEnumerable<ContentEntry> ReadTalents(IReadOnlyList<TextLine> lines)
    {
        foreach (var (category, own) in Sections(lines, l => l.Is("ModestoCondensed-Light", 16)))
        {
            foreach (var (name, body) in Sections(own, l => l.Is("FranklinGothic-Book", 11)))
            {
                var blocks = BfrdText.Blocks(body);
                var properties = new Dictionary<string, object> { ["category"] = category.Split(' ')[0].ToLowerInvariant() };
                if (Regex.Match(blocks[0], @"^\*Prerequisites?: (.+)\*$") is { Success: true } needs)
                {
                    properties["prerequisites"] = needs.Groups[1].Value;
                    blocks.RemoveAt(0);
                }

                var text = BfrdText.Join(blocks);
                if (text.Contains("select this talent multiple times", StringComparison.Ordinal)) properties["repeatable"] = true;
                yield return Entry("talent", name, text, properties);
            }
        }
    }

    /// <summary>The two ways to spend an Improvement, which the document has only inside each class's feature of that name.</summary>
    private static IEnumerable<ContentEntry> Improvements()
    {
        yield return Entry("improvement", "Ability improvement", "Increase a single ability score by 2, or increase two different ability scores by 1 each. Ability scores can’t be raised above 20 with this feature.",
            new Dictionary<string, object> { ["repeatable"] = true, ["abilityIncrease"] = 2L, ["abilityIncreaseCap"] = 20L });
        yield return Entry("improvement", "Ability and talent", "Increase one ability score by 1 and select a talent from the talent list your class names. Ability scores can’t be raised above 20 with this feature.",
            new Dictionary<string, object>
            {
                ["repeatable"] = true,
                ["abilityIncrease"] = 1L,
                ["abilityIncreaseCap"] = 20L,
                ["adds"] = YamlData.ParseList("""
                    - to: grantedTalents
                      choice: improvement-talent
                      choose: 1
                      where:
                        - property: category
                          containsPropertyOfField: { field: class, property: talentLists, also: { field: subclass, property: talentLists } }
                          message: not on your class’s talent list.
                    """)
            });
    }
}
