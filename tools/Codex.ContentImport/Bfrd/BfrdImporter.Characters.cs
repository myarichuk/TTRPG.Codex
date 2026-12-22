using System.Text.RegularExpressions;
using Codex.ContentImport.Pdf;
using Codex.Plugin.Abstractions;

namespace Codex.ContentImport.Bfrd;

/// <summary>What a character is made of: classes and subclasses, lineages, heritages, backgrounds, talents and improvements.</summary>
public sealed partial class BfrdImporter
{
    private static bool IsFeatureHeading(TextLine line) =>
        !line.IsBody && !line.IsSidebar && !line.IsTable && (line.Is("SegoeUI-Semibold", 9) || line.Is("SegoeUI-Bold", 9) || line.Is("SegoeUI-Semibold", 10.6) || line.Is("SegoeUI-Bold", 10.6) || line.Is("SegoeUI-Semibold", 12));

    /// <summary>A feature of a class: "4th, 8th, 12th, 16th, and 19th-Level Wizard Feature" under its heading, then its text.</summary>
    private sealed record Feature(string Name, List<int> Levels, string Text);

    private static IEnumerable<ContentEntry> ReadClass(BfrdText text, string name, int from, int to, string[] subclasses, IReadOnlyDictionary<string, string> skills)
    {
        var progression = text.TableLines(Enumerable.Range(from, to - from + 1).First(p => text.Lines(p, p).Any(l => l.IsTableHeader && l.Text.StartsWith(name.ToUpperInvariant() + " PROGRESSION", StringComparison.Ordinal))), name.ToUpperInvariant() + " PROGRESSION");
        var lines = text.Lines(from, to)
            .SkipWhile(l => !(l.Is("ModestoCondensed-Light", 22) && l.Text == name.ToUpperInvariant()))
            .Where(l => !(l.IsTable && l.Page == progression[0].Page && l.Y <= progression[0].Y + 1 && l.Y >= progression[^1].Y - 1))
            .ToList();
        lines = [.. lines.Take(1), .. lines.Skip(1).TakeWhile(l => !l.Is("ModestoCondensed-Light", 22))];

        // ---- The basics ----
        var sections = Sections(lines, IsFeatureHeading);
        var basics = sections.Where(s => s.Heading is "HIT POINTS" or "PROFICIENCIES").SelectMany(s => BfrdText.Blocks(s.Lines)).Select(b => Labelled(b) ?? throw new PdfImportException($"{name}: \"{b}\" has no label.")).ToDictionary(b => b.Label, b => b.Text);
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
        var features = sections.Take(firstSubclass < 0 ? sections.Count : firstSubclass).Select(ReadFeature).OfType<Feature>().ToList();
        var (_, table) = BfrdText.Table(progression);
        var column = table[0].IndexOf("FEATURES");
        var rows = new List<object>();
        var printed = new Dictionary<string, (string First, List<int> Levels)>();
        for (var level = 1; level <= 20; level++)
        {
            foreach (var title in Regex.Split(table[level][column], @",\s*(?![^(]*\))"))
            {
                var key = title == "Subclass Feature" ? $"{name} Subclass" : Regex.Replace(title, @"\s*\(.*\)$", "");
                if (printed.TryGetValue(key, out var seen))
                {
                    // Every subclass has its own text for these, and the sheet counts the improvements.
                    seen.Levels.Add(level);
                    if (title is not ("Subclass Feature" or "Improvement")) rows.Add(FeatureRow(title, level, $"See {seen.First}."));
                    continue;
                }

                var feature = features.SingleOrDefault(f => f.Name.Equals(key, StringComparison.OrdinalIgnoreCase)) ?? throw new PdfImportException($"{name}: level {level} has \"{title}\", which has no text.");
                printed[key] = (title, [level]);
                rows.Add(FeatureRow(title, level, feature.Text));
            }
        }

        foreach (var feature in features)
        {
            var levels = printed.SingleOrDefault(p => p.Key.Equals(feature.Name, StringComparison.OrdinalIgnoreCase)).Value.Levels ?? throw new PdfImportException($"{name}: \"{feature.Name}\" is not in the progression table.");
            if (!levels.SequenceEqual(feature.Levels)) throw new PdfImportException($"{name}: the text and the table give \"{feature.Name}\" at different levels.");
        }

        properties["features"] = rows;

        // ---- What the table counts ----
        if (table[0].FindIndex(h => h.EndsWith("1ST", StringComparison.Ordinal)) is >= 0 and var slots)
        {
            var cantrips = table[0].IndexOf("CANTRIPS KNOWN");
            var rituals = table[0].IndexOf("RITUALS KNOWN");
            properties["spellcasting"] = table.Skip(1).Select((row, i) =>
            {
                var bySpellLevel = row.Skip(slots).TakeWhile(c => c != "—").ToList();
                return (object)new Dictionary<string, object>
                {
                    ["level"] = (long)i + 1,
                    ["cantrips"] = Number(row[cantrips]),
                    ["rituals"] = Number(row[rituals]),
                    ["maxSpellLevel"] = (long)bySpellLevel.Count,
                    ["slots"] = string.Join('/', bySpellLevel)
                };
            }).ToList();
        }

        properties["improvementSlots"] = Enumerable.Range(1, 20).Select(object (level) => new Dictionary<string, object> { ["level"] = (long)level, ["slots"] = (long)printed["Improvement"].Levels.Count(l => l <= level) }).ToList();

        var facts = new[] { "Hit Dice", "Hit Points at 1st Level", "Hit Points at Higher Levels", "Saves", "Skills", "Armor", "Weapons", "Tools" };
        yield return Entry("class", name, string.Join("\n\n", facts.Select(f => $"**{f}:** {basics[f]}")), properties);

        // ---- The subclasses ----
        foreach (var subclass in subclasses)
        {
            var start = sections.FindIndex(s => IsSubclass(s) && s.Heading == $"{subclass.ToUpperInvariant()} SUBCLASS");
            if (start < 0) throw new PdfImportException($"{name}: no subclass \"{subclass}\".");

            var own = sections.Skip(start + 1).TakeWhile(s => !IsSubclass(s)).Select(ReadFeature).OfType<Feature>().ToList();
            var byLevel = BfrdText.Table(sections[start].Lines.Where(l => l.IsTable).ToList()).Rows.Skip(1).SelectMany(r => r[1].Split(", ").Select(f => (Name: f, Level: int.Parse(Regex.Match(r[0], @"^\d+").Value)))).ToList();
            var expected = byLevel.Select(f => $"{f.Level} {f.Name.ToUpperInvariant()}").Order().ToList();
            if (!expected.SequenceEqual(own.Select(f => $"{f.Levels.Single()} {f.Name.ToUpperInvariant()}").Order())) throw new PdfImportException($"{subclass}: its table and its features differ.");

            yield return Entry("subclass", subclass, BfrdText.Join(BfrdText.Blocks(sections[start].Lines.Where(l => !l.IsTable).ToList())), new Dictionary<string, object>
            {
                ["class"] = Slug(name),
                ["features"] = byLevel.Select(object (f) => FeatureRow(f.Name, f.Level, own.Single(o => o.Name.Equals(f.Name, StringComparison.OrdinalIgnoreCase)).Text)).ToList()
            });
        }
    }

    /// <summary>"WEAPON MASTER SUBCLASS" starts a subclass; "FIGHTER SUBCLASS" is the feature that offers them, and has a level line.</summary>
    private static bool IsSubclass((string Heading, List<TextLine> Lines) section) => section.Heading.EndsWith(" SUBCLASS", StringComparison.Ordinal) && ReadFeature(section) == null;

    private static Feature? ReadFeature((string Heading, List<TextLine> Lines) section)
    {
        var blocks = BfrdText.Blocks(section.Lines);
        if (blocks.Count == 0 || Regex.Match(blocks[0], @"^\*(.+)-Level .+ Feature\*$") is not { Success: true } levels) return null;

        return new Feature(section.Heading, Regex.Matches(levels.Groups[1].Value, @"\d+").Select(m => int.Parse(m.Value)).ToList(), BfrdText.Join(blocks.Skip(1).ToList()));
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
