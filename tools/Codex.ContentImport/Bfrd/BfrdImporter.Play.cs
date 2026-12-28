using System.Globalization;
using System.Text.RegularExpressions;
using Codex.ContentImport.Pdf;
using Codex.Plugin.Abstractions;

namespace Codex.ContentImport.Bfrd;

/// <summary>What comes up at the table: spells and rituals, conditions, and creatures.</summary>
public sealed partial class BfrdImporter
{
    private static readonly string[] SpellFacts = ["Casting Time", "Range", "Components", "Duration"];
    private static readonly string[] Schools = ["Abjuration", "Conjuration", "Divination", "Enchantment", "Evocation", "Illusion", "Necromancy", "Transmutation"];
    private static readonly string[] Sources = ["Arcane", "Divine", "Primordial", "Wyrd"];

    /// <summary>Tables printed under another spell than the one whose text sends the reader to them, by their first line.</summary>
    private static readonly (string Title, string Spell)[] StrayTables = [("DESTINATION ACCURACY", "TELEPORT"), ("d8 COLOR RAY", "PRISMATIC SPRAY")];

    private static IEnumerable<ContentEntry> ReadConditions(IReadOnlyList<TextLine> lines) =>
        Sections(lines, l => l.Is("ModestoCondensed-Light", 16)).Select(s => Entry("condition", BfrdText.TitleCase(s.Heading), BfrdText.Join(BfrdText.Blocks(s.Lines))));

    // ---- Spells ----

    private static List<ContentEntry> ReadSpells(BfrdText text)
    {
        const int firstList = 176, titlePage = 181, last = 257;
        // The spell lists end on the title's page, above it in both columns. The second column's first line is a little higher than the title.
        // The big letters and the title of the rituals stand between spells.
        var lines = text.Lines(titlePage, last);
        var title = lines.Single(l => l.Text == "Spell Descriptions");
        bool IsList(TextLine l) => l.Page < titlePage || (l.Page == titlePage && l.Y >= title.Y + 20);
        var descriptions = lines.Where(l => l != title && !IsList(l)).Where(l => !l.Font.StartsWith("ModestoCondensed", StringComparison.Ordinal)).ToList();
        var sections = Sections(descriptions, l => l.Is("SegoeUIBlack", 9));

        foreach (var (table, spell) in StrayTables)
        {
            var away = sections.SingleOrDefault(s => s.Lines.Any(l => l.Text == table)).Lines ?? throw new PdfImportException($"No table \"{table}\" among the spells.");
            sections.Single(s => s.Heading == spell).Lines.AddRange(away.Where(l => l.IsTable));
            away.RemoveAll(l => l.IsTable);
        }

        var spells = sections.Select(s => ReadSpell(BfrdText.TitleCase(s.Heading), s.Lines)).ToList();
        CheckAgainstLists(spells, text.ListLines(firstList, titlePage).Where(IsList));
        return spells;
    }

    /// <summary>The document lists every spell under each of its sources. A spell that is in the lists and was not read, or the other way round, stops the import.</summary>
    private static void CheckAgainstLists(List<ContentEntry> spells, IEnumerable<TextLine> lists)
    {
        // A long name leaves its school on the next line.
        var listed = Regex.Matches(string.Join("\n", lists.Select(l => l.Text)), $@"^(.+)[ \n]\((?:{string.Join('|', Schools)})\)$", RegexOptions.Multiline).Select(m => Slug(m.Groups[1].Value)).ToList();
        var read = spells.SelectMany(s => ((List<object>)s.Properties["sources"]).Select(_ => s.Id)).ToList();
        var wrong = listed.Concat(read).Distinct().Where(id => listed.Count(l => l == id) != read.Count(r => r == id)).Order().ToList();
        if (wrong.Count > 0) throw new PdfImportException($"The spell lists and the spells read do not agree on: {string.Join(", ", wrong)}.");
    }

    private static ContentEntry ReadSpell(string name, List<TextLine> lines)
    {
        var blocks = BfrdText.Blocks(lines);
        var kind = Regex.Match(blocks[0], @"^\*(?:(\d)(?:st|nd|rd|th)-Circle )?([\w, ]+?)( Cantrip)?( Ritual)? \((\w+)\)\*$");
        var facts = blocks.Skip(1).Take(4).Select(b => Labelled(b)).ToList();
        if (!kind.Success || kind.Groups[1].Success == kind.Groups[3].Success || !Schools.Contains(kind.Groups[5].Value) || !facts.Select(f => f?.Label).SequenceEqual(SpellFacts) || blocks.Count < 6)
        {
            throw new PdfImportException($"Page {lines[0].Page}: \"{name}\" is not set like a spell: {string.Join(" / ", blocks.Take(5))}");
        }

        var sources = Names(kind.Groups[2].Value).ToList();
        if (sources.Except(Sources).Any()) throw new PdfImportException($"\"{name}\" has an unknown source: {kind.Groups[2].Value}.");

        var components = Regex.Match(facts[2]!.Value.Text, @"^([VSM](?:, [VSM])*)(?: \((.+)\))?$");
        if (!components.Success) throw new PdfImportException($"\"{name}\" has unknown components: {facts[2]!.Value.Text}.");

        var text = BfrdText.Join(blocks.Skip(5).ToList());
        var duration = facts[3]!.Value.Text;
        var properties = new Dictionary<string, object>
        {
            ["level"] = kind.Groups[1].Success ? Number(kind.Groups[1].Value) : 0L,
            ["school"] = kind.Groups[5].Value,
            ["sources"] = sources.ToList<object>(),
            ["ritual"] = kind.Groups[4].Success,
            ["castingTime"] = facts[0]!.Value.Text,
            ["range"] = facts[1]!.Value.Text,
            ["components"] = components.Groups[1].Value.Split(", ").ToList<object>()
        };
        if (components.Groups[2].Success) properties["material"] = components.Groups[2].Value;
        properties["duration"] = duration;
        properties["concentration"] = duration.StartsWith("Concentration", StringComparison.Ordinal);
        if (SpellConditions.With("bfrd", Slug(name), text, UseData.ForSpell(AsSrd(text))) is { } use) properties["use"] = use;
        return Entry("spell", name, text, properties);
    }

    /// <summary>The words <see cref="UseData"/> looks for, which are the SRD 5.2.1's, in place of the BFRD's.</summary>
    private static string AsSrd(string text)
    {
        text = text.Replace("**", "").Replace("*", "");
        foreach (var (key, name) in new[] { ("STR", "Strength"), ("DEX", "Dexterity"), ("CON", "Constitution"), ("INT", "Intelligence"), ("WIS", "Wisdom"), ("CHA", "Charisma") }) text = text.Replace($"{key} save", $"{name} saving throw");
        text = Regex.Replace(text, @"\b(acid|bludgeoning|cold|fire|force|lightning|necrotic|piercing|poison|psychic|radiant|slashing|thunder) damage", m => char.ToUpperInvariant(m.Value[0]) + m.Value[1..]);
        text = Regex.Replace(text, @"for (each|every) (?:spell slot|slot|circle) above", "for $1 slot level above");
        text = Regex.Replace(text, @"when you reach 5th level \((\w+)\), 11th level \((\w+)\),? and 17th level \((\w+)\)", "at levels 5 ($1), 11 ($2), and 17 ($3)");
        return Regex.Replace(text, @"\b(regains?) (a number of )?(hit points|HP) equal to", "$1 Hit Points equal to");
    }

    // ---- Creatures ----

    private static readonly string[] CreatureLabels = ["Armor Class", "Hit Points", "Speed", "Perception", "Vulnerable", "Resistant", "Immune", "Senses", "Languages"];

    /// <summary>The sections of a stat block after its traits, and the property each one fills. What a dragon's lair does is no action of the dragon's, so it is only in the text.</summary>
    private static readonly Dictionary<string, string?> CreatureSections = new()
    {
        ["ACTIONS"] = "actions", ["BONUS ACTION"] = "bonusActions", ["BONUS ACTIONS"] = "bonusActions", ["REACTION"] = "reactions", ["REACTIONS"] = "reactions", ["LEGENDARY ACTIONS"] = "legendaryActions",
        ["LAIR ACTIONS"] = null, ["REGIONAL EFFECTS"] = null
    };

    private const string AbilityRow = "STR DEX CON INT WIS CHA";

    private static readonly string[] Abilities = ["strength", "dexterity", "constitution", "intelligence", "wisdom", "charisma"];

    private static List<ContentEntry> ReadCreatures(BfrdText text, int from, int to)
    {
        var xp = text.TableLines(258, "EXPERIENCE POINTS BY CHALLENGE RATING").Skip(1).SelectMany(l => Regex.Matches(l.Text, @"(\d+(?:/\d)?) ([\d,]+)")).ToDictionary(m => m.Groups[1].Value, m => Number(m.Groups[2].Value));
        var proficiency = text.TableLines(259, "PROFICIENCY BONUS BY CHALLENGE RATING").Skip(1).SelectMany(l => Regex.Matches(l.Text, @"(\d+)(?:–\d+|\+) \+(\d)")).Select(m => (From: Number(m.Groups[1].Value), Bonus: Number(m.Groups[2].Value))).OrderByDescending(r => r.From).ToList();
        var lines = text.Lines(from, to);
        var creatures = Sections(lines, l => Regex.IsMatch(l.Text, @"\bCR [\d/]+$") && (l.Is("SegoeUIBlack", 9) || l.Is("SegoeUI-Bold", 9))).Select(s => ReadCreature(s.Heading, s.Lines, xp, proficiency)).ToList();

        // Every stat block has one row of abilities, so a heading that was not seen as one shows here.
        var blocks = lines.Count(l => l.Text == AbilityRow);
        return blocks == creatures.Count ? creatures : throw new PdfImportException($"Pages {from}-{to} have {blocks} stat blocks, and {creatures.Count} were read.");
    }

    /// <summary>The name as it is said: the document sorts some by their family, "Wolf, Dire" and "Bat, Swarm of Bats".</summary>
    private static string CreatureName(string printed) => printed.Split(", ") switch
    {
        [_, var swarm] when swarm.StartsWith("Swarm of ", StringComparison.Ordinal) => swarm,
        ["Insect", var insect] => insect,
        [var family, var kind] => $"{kind} {family}",
        _ => printed
    };

    private static ContentEntry ReadCreature(string heading, List<TextLine> lines, Dictionary<string, long> xp, List<(long From, long Bonus)> proficiency)
    {
        var title = Regex.Match(heading, @"^(.+?)\W+CR ([\d/]+)$");
        var (name, rating) = (CreatureName(title.Groups[1].Value), title.Groups[2].Value);
        PdfImportException Bad(string what) => new($"Page {lines[0].Page}: the stat block of \"{name}\" {what}.");

        // A family's own heading and its lore ("ANGELS") stand between two stat blocks.
        lines = lines.TakeWhile(l => !l.Font.StartsWith("ModestoCondensed", StringComparison.Ordinal)).ToList();
        var scores = lines.FindIndex(l => l.Text == AbilityRow);
        if (scores < 0 || scores + 1 >= lines.Count) throw Bad("has no ability modifiers");

        // ---- The top: type, then a line for each label ----
        var top = BfrdText.Blocks(lines.Take(scores).ToList(), hanging: true);
        var type = Regex.Match(top[0], @"^\*(Tiny|Small|Medium|Large|Huge|Gargantuan) (Swarm of Tiny \w+|\w+)(?: \((.+)\))?\*$");
        if (!type.Success) throw Bad($"has the type line \"{top[0]}\"");

        var labels = new Dictionary<string, string>();
        foreach (var block in top.Skip(1))
        {
            var plain = block.Replace("*", "");
            var label = CreatureLabels.FirstOrDefault(l => plain.StartsWith(l + " ", StringComparison.Ordinal)) ?? throw Bad($"has the line \"{block}\"");
            labels[label] = plain[(label.Length + 1)..];
        }

        // One creature has no Perception line, and two have no Languages. Heavy armor adds "(10 without armor)" to Stealth, which stays in the text.
        var watch = Regex.Match(labels.GetValueOrDefault("Perception", ""), @"^(\d+) Stealth (\d+)(?: \(.+\))?$");
        var armor = Regex.Match(labels["Armor Class"], @"^(\d+)");
        var modifiers = lines[scores + 1].Text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Number).ToList();
        if (watch.Success != labels.ContainsKey("Perception") || !armor.Success || modifiers.Count != 6) throw Bad($"has numbers that do not read as numbers: {labels["Armor Class"]}, {labels.GetValueOrDefault("Perception")}, {lines[scores + 1].Text}");

        var properties = new Dictionary<string, object>
        {
            ["size"] = type.Groups[1].Value,
            ["creatureType"] = type.Groups[2].Value.ToLowerInvariant()
        };
        if (type.Groups[3].Success) properties["creatureTags"] = type.Groups[3].Value.Split(", ").ToList<object>();
        properties["armorClass"] = Number(armor.Value);
        if (labels["Armor Class"].Length > armor.Length) properties["armorNote"] = Regex.Replace(labels["Armor Class"][armor.Length..].Trim(), @"^\(([^()]*)\)$", "$1");
        properties["hitPoints"] = Number(labels["Hit Points"]);
        properties["speed"] = labels["Speed"];
        for (var i = 0; i < 6; i++) properties[Abilities[i]] = modifiers[i];
        properties["challengeRating"] = rating;
        properties["xp"] = xp[rating];
        properties["proficiencyBonus"] = proficiency.First(r => r.From <= (rating.Contains('/') ? 0 : Number(rating))).Bonus;
        if (watch.Success)
        {
            var (perception, stealth) = (Number(watch.Groups[1].Value), Number(watch.Groups[2].Value));
            properties["perception"] = perception;
            properties["stealth"] = stealth;

            // The two values are 10 and the skill, so a creature that is better at one than its ability says has the skill.
            var skills = new[] { (Name: "Perception", Value: perception, Ability: modifiers[4]), (Name: "Stealth", Value: stealth, Ability: modifiers[1]) }.Where(s => s.Value - 10 != s.Ability).Select(s => $"{s.Name} {s.Value - 10:+0;-0;+0}").ToList();
            if (skills.Count > 0) properties["skills"] = string.Join(", ", skills);
        }

        foreach (var (label, key) in new[] { ("Senses", "senses"), ("Languages", "languages") })
        {
            if (labels.TryGetValue(label, out var value) && value != "—") properties[key] = value;
        }

        foreach (var (label, key) in new[] { ("Vulnerable", "vulnerabilities"), ("Resistant", "resistances"), ("Immune", "immunities") })
        {
            // "bludgeoning, piercing, and slashing damage from nonmagical attacks" is one thing: apart, the first would hold for magic too.
            if (labels.TryGetValue(label, out var list)) properties[key] = Regex.Split(list, @"\s*[|;]\s*").SelectMany(p => p.EndsWith("nonmagical attacks", StringComparison.Ordinal) ? [p] : Regex.Split(p, @",\s*")).ToList<object>();
        }

        // ---- The traits, and the sections under them ----
        var description = new List<string> { top[0], string.Join("  \n", top.Skip(1).Append($"**Challenge** {rating} ({xp[rating].ToString("N0", CultureInfo.InvariantCulture)} XP)")) };
        description.Add($"| STR | DEX | CON | INT | WIS | CHA |\n|---|---|---|---|---|---|\n| {string.Join(" | ", modifiers.Select(m => $"{m:+0;-0;+0}"))} |");
        string? section = "traits";
        var open = new List<TextLine>();
        void Close()
        {
            var rows = new List<object>();
            foreach (var block in BfrdText.Blocks(open, hanging: true))
            {
                if (section == null) description.Add(block);
                else if (Regex.Match(block, @"^\*\*([^*]+?)(?:\.\*\*|\*\*\.|(?<=[!?])\*\*)\s*(.*)$", RegexOptions.Singleline) is { Success: true } row) rows.Add(Row(row.Groups[1].Value, row.Groups[2].Value));
                else if (rows.Count > 0 && rows[^1] is Dictionary<string, object> last) last["description"] = $"{last["description"]}{(block.StartsWith("- ", StringComparison.Ordinal) && ((string)last["description"]).Split('\n')[^1].StartsWith("- ", StringComparison.Ordinal) ? "\n" : "\n\n")}{block}";
                else if (section == "legendaryActions") description.Add(block);
                else throw Bad($"has text before the first of its {section}: \"{block}\"");
            }

            if (rows.Count > 0) properties[section!] = rows;
            description.AddRange(rows.Cast<Dictionary<string, object>>().Select(r => $"**{r["name"]}{(r["name"] is string n && n[^1] is '!' or '?' ? "" : ".")}** {r["description"]}"));
            open.Clear();
        }

        foreach (var line in lines.Skip(scores + 2))
        {
            if (line.IsBody)
            {
                open.Add(line);
                continue;
            }

            Close();
            if (!CreatureSections.TryGetValue(line.Text, out section)) throw Bad($"has the heading \"{line.Text}\"");
            if (section != null && properties.ContainsKey(section)) throw Bad($"has two sections of {section}");
            description.Add($"**{BfrdText.TitleCase(line.Text)}**");
        }

        Close();
        return Entry("monster", name, string.Join("\n\n", description), properties);
    }
}
