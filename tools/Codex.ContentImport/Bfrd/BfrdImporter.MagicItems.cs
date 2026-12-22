using System.Text.RegularExpressions;
using Codex.ContentImport.Pdf;
using Codex.Plugin.Abstractions;

namespace Codex.ContentImport.Bfrd;

/// <summary>The magic items of pages 108 to 141.</summary>
public sealed partial class BfrdImporter
{
    private static readonly string[] Rarities = ["Common", "Uncommon", "Rare", "Very Rare", "Legendary"];

    /// <summary>Tables printed at the top of a page, under another item than their own.</summary>
    private static readonly (int Page, string Title, string Item)[] StrayItemTables =
        [(109, "LEVERS ON THE APPARATUS", "Apparatus of the Crab"), (132, "PATCH EFFECTS", "Robe of Useful Items"), (141, "WAND OF WONDER EFFECTS", "Wand of Wonder")];

    private static List<ContentEntry> ReadMagicItems(BfrdText text)
    {
        // Two tables have some of their lines in a size of their own, one of them that of the sidebars, which there are none of here.
        var lines = text.Lines(108, 141).SkipWhile(l => l.Text != "MAGIC ITEM DESCRIPTIONS").TakeWhile(l => l.Text != "PLAYING THE GAME")
            .Select(l => l.Is("SegoeUI-Semilight", 8.5) || l.Is("SegoeUI-Semilight", 8.4) ? Sized(l, 8) : l.Is("SegoeUI-Bold", 7) ? Sized(l, 7.4) : l).ToList();
        var sections = Sections(lines, l => l.Is("SegoeUI-Semibold", 10.4));

        foreach (var (page, title, item) in StrayItemTables)
        {
            var table = text.TableLines(page, title);
            foreach (var (_, others) in sections) others.RemoveAll(l => l.Page == page && l.IsTable && table.Any(t => Math.Abs(t.Y - l.Y) < 1));
            sections.Single(s => s.Heading == item).Lines.AddRange(table);
        }

        return sections.Select(s => ReadMagicItem(s.Heading, s.Lines)).ToList();
    }

    private static TextLine Sized(TextLine line, double size) => line with { Words = line.Words.Select(w => w with { Size = size }).ToList() };

    private static ContentEntry ReadMagicItem(string name, List<TextLine> lines)
    {
        // "Weapon (Any Sword), Rare        5,000 gp +", "(Requires Attunement)        base weapon cost": the price stands to the right of the kind.
        var (kind, price, facts) = (string.Empty, string.Empty, 0);
        while (facts == 0 || (lines[facts].Font.EndsWith("-It", StringComparison.Ordinal) && (kind.Count(c => c == '(') > kind.Count(c => c == ')') || Regex.IsMatch(lines[facts].Text, @"^ ?\(Requires|^(?:Very Rare|Legendary) \("))))
        {
            var words = lines[facts++].Words;
            var gap = Enumerable.Range(1, words.Count - 1).Where(i => words[i].Left - words[i - 1].Right > 8).DefaultIfEmpty(words.Count).First();
            string Said(IEnumerable<TextWord> some) => string.Concat(some.Select(w => w.Spaced ? $" {w.Text}" : w.Text)).Trim();
            (kind, price) = ($"{kind} {Said(words.Take(gap))}".Trim(), $"{price} {Said(words.Skip(gap))}".Trim());
        }

        var read = Regex.Match(kind, $@"^(?<kind>Wondrous Item|\w+)(?: \((?<which>(?!Requires).+?)\))?,? (?<rarity>Rarity Varies|Rarity by Figurine|Very Rare|{string.Join('|', Rarities)})(?: (?<attune>\(Requires Attunement(?: .+)?\)))?$");
        if (!read.Success || price.Length == 0) throw new PdfImportException($"{name}: \"{kind}\", \"{price}\" is no kind, rarity and price.");

        var rarity = read.Groups["rarity"].Value;
        var properties = new Dictionary<string, object>
        {
            ["category"] = read.Groups["kind"].Value == "Rode" ? "Rod" : read.Groups["kind"].Value, // so it is printed, once
            ["rarity"] = Rarities.Contains(rarity) ? rarity : "Varies",
            ["cost"] = price == "Price Varies" ? "Varies" : price,
            ["attunement"] = read.Groups["attune"].Success
        };
        if (read.Groups["which"].Success) properties["appliesTo"] = read.Groups["which"].Value;

        // The creature that one item turns into, at the end as a sidebar would be.
        var body = lines.Skip(facts).ToList();
        var creature = body.FindIndex(l => l.Is("SegoeUIBlack", 9));
        var numbers = body.FindIndex(l => l.Text == AbilityRow) + 1;
        var parts = BfrdText.Blocks(creature < 0 ? body : [.. body.Take(creature), .. body.Skip(numbers + 1)]);
        if (creature >= 0) parts.AddRange([$"**{body[creature].Text}**", Stats(body.Skip(creature + 1).Take(numbers - creature - 2)), AbilityTable(body[numbers - 1], body[numbers])]);
        if (Regex.Match(read.Groups["attune"].Value, @"^\((.+ (?:by|Outdoors) .+)\)$") is { Success: true } by) parts.Insert(0, $"*{by.Groups[1].Value}*");
        return Entry("magic-item", name, BfrdText.Join(parts), properties);
    }
}
