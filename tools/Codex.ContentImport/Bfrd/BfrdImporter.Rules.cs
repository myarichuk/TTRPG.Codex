using System.Text.RegularExpressions;
using Codex.Plugin.Abstractions;
using Codex.ContentImport.Pdf;

namespace Codex.ContentImport.Bfrd;

/// <summary>The rules text: how to make a character, play, run the game and read a stat block. One entry for each rule somebody would look up.</summary>
public sealed partial class BfrdImporter
{
    /// <summary>A stretch of rules. The first heading that counts is <paramref name="Start"/>, and reading stops at <paramref name="End"/> (or at the last page).</summary>
    /// <param name="Suffix">Set where the headings mean nothing alone: "Range" of the elements of a spell is "Range (Spell)".</param>
    /// <param name="EndsAcross">The heading it ends at runs across both columns, so the right column above it still belongs to this chapter.</param>
    private sealed record Chapter(string Category, int From, int To, string Start, string? End = null, string? Suffix = null, bool EndsAcross = false);

    private static readonly Chapter[] Chapters =
    [
        new("Character Creation", 3, 4, "CHOOSE A CLASS", "Leveling Up"),
        new("Leveling Up", 4, 6, "Leveling Up"),
        new("Equipment", 89, 92, "Currency", "SPECIAL GEAR"),
        new("Equipment", 100, 101, "Mounts", "Firearms"),
        new("Firearms", 101, 102, "Firearms", "SPECIAL WEAPONS"),
        new("Siege Weapons", 103, 103, "Siege Weapons", "SIEGE WEAPON DESCRIPTIONS"),
        new("Vehicles", 105, 106, "Vehicles", "VEHICLE DESCRIPTIONS"),
        new("Magic Items", 107, 108, "Magic Items", "MAGIC ITEM DESCRIPTIONS"),
        new("Playing the Game", 142, 146, "ABILITY MODIFIERS", "Adventuring"),
        new("Adventuring", 146, 150, "Adventuring", "Planes of Existence"),
        new("Planes of Existence", 150, 150, "Planes of Existence"),
        new("Life and Death", 151, 154, "Life and Death", "Encounter Gameplay"),
        new("Encounter Gameplay", 154, 162, "Encounter Gameplay", "Between Adventures"),
        new("Between Adventures", 162, 164, "Between Adventures"),
        new("Attitude", 165, 166, "Attitude", "Dread"),
        new("Dread", 166, 167, "Dread", "Environmental Hazards"),
        new("Environmental Hazards", 167, 168, "Environmental Hazards", "CURSE DESCRIPTIONS"),
        new("Spellcasting", 172, 174, "SOURCES OF MAGIC", "Elements of a Spell"),
        new("Elements of a Spell", 174, 176, "Elements of a Spell", "Spell Lists", "Spell", EndsAcross: true),
        new("Elements of a Stat Block", 258, 264, "Elements of a Stat Block", "Legendary Creatures", "Stat Block"),
        new("Legendary Creatures", 264, 264, "Legendary Creatures"),
    ];

    /// <summary>The sections whose parts are rules of their own. Every other section stays in one piece, with its headings in the text.</summary>
    private static readonly HashSet<string> Split = new(StringComparer.Ordinal)
    {
        "ARMOR", "WEAPONS", "THE THREE TYPES OF CHECKS", "SKILL DESCRIPTIONS", "MOVEMENT", "INTERACTING WITH ITEMS", "SENSES", "DAMAGE", "HEALING",
        "OTHER FORMS OF HARM", "COMBAT ENCOUNTERS", "ACTIONS IN COMBAT", "SPECIAL MELEE ATTACKS", "SPECIAL COMBAT RULES", "DOWNTIME ACTIVITIES", "SCHOOLS OF MAGIC",
    };

    private static List<ContentEntry> ReadRules(BfrdText text)
    {
        var rules = Chapters.SelectMany(c => ReadChapter(text, c)).ToList();

        // The table of armor runs across the foot of page 90, with a note under it that the gutter cuts in two.
        var foot = text.Lines(90, 90).Where(IsArmorTable).ToList();
        var note = string.Concat(foot.Where(l => l.Is("SegoeUI-Semilight", 7.5)).Select(l => l.Text.Trim()));
        rules.Single(r => r.Name == "Armor Types & Proficiencies").Description += $"\n\n{string.Join("\n\n", BfrdText.Blocks(foot.Where(l => l.IsTable).ToList()))}\n\nPadded armor, shield: {note}";

        // Dread is a chapter, and a paragraph that points to it: where a name comes twice, the one without a chapter of its own says where it is from.
        foreach (var same in rules.GroupBy(r => r.Id).Where(g => g.Count() > 1).SelectMany(g => g).Where(r => !r.Name.Equals(r.Properties["category"])).ToList())
        {
            same.Name += $" ({same.Properties["category"]})";
            same.Id = Slug(same.Name);
        }

        return rules;
    }

    private static bool IsArmorTable(TextLine line) => line.Page == 90 && line.Y < 360;

    private static IEnumerable<ContentEntry> ReadChapter(BfrdText text, Chapter chapter)
    {
        var lines = JoinHeadings(text.Lines(chapter.From, chapter.To));
        var start = lines.FindIndex(l => l.Text == chapter.Start);
        var end = chapter.End == null ? lines.Count : lines.FindIndex(l => l.Text == chapter.End);
        if (start < 0 || end < start) throw new PdfImportException($"The chapter \"{chapter.Category}\" is not where it was.");

        var open = new List<(int Rank, string Text)>();
        var sections = new List<(string Heading, List<TextLine> Lines)>();
        var above = chapter.EndsAcross ? lines.Where(l => l.Page == lines[end].Page && l.Column > lines[end].Column && l.Y > lines[end].Y) : [];
        lines = [.. lines[start..end], .. above];
        var sidebars = new List<(string Heading, List<TextLine> Lines)>();
        for (var i = 0; i < lines.Count; i++)
        {
            // A box is a rule of its own ("Advantage and Disadvantage"), and may go on in the next column. So may its table.
            if (lines[i].Is("ModestoCondensed-Bold", 12))
            {
                sidebars.Add((lines[i].Text, []));
                continue;
            }

            if (sidebars.Count > 0 && (lines[i].IsSidebar || (lines[i].IsTable && sidebars[^1].Lines.Contains(lines[i - 1]))))
            {
                sidebars[^1].Lines.Add(lines[i]);
                continue;
            }

            var rank = HeadingRank(lines[i]);
            if (rank > 0) open.RemoveAll(h => h.Rank >= rank);

            // "FIREARMS" comes right under "Firearms".
            if (rank > 0 && open.Count > 0 && open[^1].Text.Equals(lines[i].Text, StringComparison.OrdinalIgnoreCase))
            {
                open.Add((rank, lines[i].Text));
                continue;
            }

            // The four hazards among the rules are entries of their own type.
            if (i + 1 < lines.Count && HazardKind.IsMatch(lines[i + 1].Text))
            {
                i += lines.Skip(i + 1).TakeWhile(l => HeadingRank(l) == 0).Count();
                continue;
            }

            // A part of a section that stays whole is not a rule of its own.
            if (rank > 0 && open.All(h => h.Rank == 1 || (chapter.Suffix == null && Split.Contains(h.Text))))
            {
                sections.Add((lines[i].Text, []));
                open.Add((rank, lines[i].Text));
            }
            else sections[^1].Lines.Add(lines[i]);
        }

        foreach (var (heading, body) in sections.Concat(sidebars).Where(s => s.Lines.Count > 0))
        {
            var name = heading == heading.ToUpperInvariant() ? BfrdText.TitleCase(heading.TrimEnd('.')) : heading;

            // "Armor Class (AC)" gives way to "Armor Class (Stat Block)".
            if (chapter.Suffix != null && name != chapter.Category && !sidebars.Exists(s => s.Heading == heading)) name = $"{name.Split(" (")[0]} ({chapter.Suffix})";
            yield return Entry("rule", name, string.Join("\n\n", BfrdText.Blocks(body)), new() { ["category"] = body[0].Text.StartsWith("Associated Ability", StringComparison.Ordinal) ? "Skills" : chapter.Category });
        }
    }

    /// <summary>1 for a chapter's heading, 2 to 4 for those inside it, and 0 for text.</summary>
    private static int HeadingRank(TextLine line) =>
        line.Is("ModestoCondensed", 24) ? 1 : line.Is("ModestoCondensed-Light", 16) ? 2 : line.Is("SegoeUI-Semibold", 10.6) ? 3 : line.Is("SegoeUI-Semibold", 9) ? 4 : 0;

    /// <summary>The lines with a heading of two lines as one, and without the big titles, which run across both columns, as one table does.</summary>
    private static List<TextLine> JoinHeadings(List<TextLine> lines)
    {
        var result = new List<TextLine>();

        // The parts of a siege weapon have headings in the font of a box.
        foreach (var line in lines.Select(l => l.Is("SegoeUI-Semibold", 8.4) && l.Text == l.Text.ToUpperInvariant() ? l with { Words = l.Words.Select(w => w with { Size = 9 }).ToList() } : l).Where(l => !l.Is("ModestoCondensed-Bold", 40) && !IsArmorTable(l)))
        {
            if (HeadingRank(line) > 0 && result.Count > 0 && result[^1] is var last && HeadingRank(last) == HeadingRank(line) && last.Column == line.Column && last.Y - line.Y is > 0 and < 13)
            {
                result[^1] = last with { Y = line.Y, Words = [.. last.Words, .. line.Words.Select((w, i) => i == 0 ? w with { Spaced = true } : w)] };
            }
            else result.Add(line);
        }

        return result;
    }

    // ---- Curses, diseases, hazards and traps ----

    private static readonly Regex HazardKind = new(@"^(Curse|Disease|Hazard|Trap)(?: \((.+)\))?$");

    private static IEnumerable<ContentEntry> ReadHazards(BfrdText text)
    {
        // Each has its kind in italics under its name, whichever of two fonts the name is in.
        var lines = text.Lines(154, 155).Concat(text.Lines(168, 171)).ToList();
        for (var i = 1; i < lines.Count; i++)
        {
            if (!HazardKind.IsMatch(lines[i].Text)) continue;

            var next = lines.FindIndex(i + 1, l => HazardKind.IsMatch(l.Text));
            var body = lines[(i + 1)..(next < 0 ? lines.Count : next - 1)].TakeWhile(l => HeadingRank(l) == 0).ToList();
            var properties = new Dictionary<string, object> { ["kind"] = lines[i].Text };
            var description = new List<string>();
            var key = string.Empty;
            foreach (var block in BfrdText.Blocks(body))
            {
                var (label, value) = Labelled(block) ?? (string.Empty, block);
                if (label.Length > 0)
                {
                    key = label switch { "Trigger" => "trigger", "Effects" => "effect", "Resolution" => "resolution", _ => throw new PdfImportException($"{lines[i - 1].Text} has a part \"{label}\".") };
                    properties[key] = value;
                }
                else if (key.Length == 0) description.Add(value);
                else properties[key] = $"{properties[key]}\n\n{value}";
            }

            if (properties.Count != 4) throw new PdfImportException($"{lines[i - 1].Text} lacks a trigger, an effect or a resolution.");
            var name = lines[i - 1].Text;
            yield return Entry("hazard", name == name.ToUpperInvariant() ? BfrdText.TitleCase(name) : name, string.Join("\n\n", description), properties);
        }
    }

    // ---- Gods ----

    /// <summary>The word on all of them, and one entry for each pantheon with its table of gods, which is printed apart from it.</summary>
    private static IEnumerable<ContentEntry> ReadPantheons(BfrdText text)
    {
        var lines = text.Lines(87, 88);
        foreach (var (heading, body) in Sections(lines, l => HeadingRank(l) is 1 or 2))
        {
            var table = $"{heading.Split(' ')[0]} DEITIES";
            var blocks = BfrdText.Blocks(body.Where(l => !l.IsTable).ToList());
            if (lines.Find(l => l.Text == table) is { } title) blocks.AddRange(BfrdText.Blocks(text.TableLines(title.Page, table)));
            yield return Entry("lore", heading == heading.ToUpperInvariant() ? BfrdText.TitleCase(heading) : heading, string.Join("\n\n", blocks), new() { ["category"] = "Pantheon" });
        }
    }

    // ---- Languages ----

    /// <summary>The document has no list of languages, and a character has to know some. These are the ones its heritages, classes and creatures name.</summary>
    private static readonly string[] Languages =
    [
        "Abyssal", "Aquan", "Auran", "Celestial", "Common", "Deep Speech", "Draconic", "Druidic", "Dwarvish", "Elvish", "Giant", "Gnomish", "Goblin", "Halfling", "Ignan",
        "Infernal", "Orcish", "Primordial", "Sylvan", "Terran", "Thieves’ Cant", "Undercommon", "Void Speech",
    ];
}
