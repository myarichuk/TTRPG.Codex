using System.Text.RegularExpressions;
using Codex.ContentImport.Pdf;
using Codex.Plugin.Abstractions;

namespace Codex.ContentImport.Bfrd;

/// <summary>Weapons, armor, gear, tools, mounts, siege weapons and vehicles: pages 89 to 107. The prices come from tables, and most of the words from the text around them.</summary>
public sealed partial class BfrdImporter
{
    /// <summary>One thing of a table. <see cref="Unit"/>: how much of it the price buys, "20" arrows or a "flask".</summary>
    private sealed record Item(string Group, string Name, string Unit, List<string> Cells);

    /// <summary>What the table of gunpowder calls by its container alone.</summary>
    private static readonly string[] OfGunpowder = ["Barrel", "Horn", "Keg", "Ounce"];

    /// <summary>The armors whose name does not say that they are armor.</summary>
    private static readonly string[] ArmorByMaterial = ["Padded", "Leather", "Studded leather", "Hide"];

    private static IEnumerable<ContentEntry> ReadEquipment(BfrdText text)
    {
        // Page 95 is all table. The packs of page 94 are a sidebar, which is read apart.
        var labels = RunIns([.. text.Lines(89, 94), .. text.Lines(96, 97), .. text.Lines(100, 100), .. text.Lines(102, 103)]);
        var options = Sections(text.Lines(91, 92), l => l.Is("SegoeUI-Semibold", 9) || l.Is("SegoeUI-Semibold", 10.6))
            .Concat(Sections(text.Lines(101, 101), l => l.Is("SegoeUI-Semibold", 9)))
            .GroupBy(s => BfrdText.TitleCase(s.Heading)).ToDictionary(g => g.Key, g => BfrdText.Join(BfrdText.Blocks(g.First().Lines)));

        return
        [
            .. ReadWeapons(Items(6, Body(text.TableLines(93, "WEAPONS"))), labels, options, firearms: false),
            .. ReadWeapons(Items(6, Body(text.TableLines(102, "FIREARM WEAPONS"))), labels, options, firearms: true),
            .. Items(5, Body(text.TableLines(90, "ARMOR COST"))).Select(i => ReadArmor(i, labels)),
            .. ReadGear(text, labels),
            .. ReadPacks(text.Lines(94, 94)),
            .. ReadTools(text),
            .. ReadMounts(text, labels),
            .. ReadSiegeWeapons(text),
            .. ReadVehicles(text)
        ];
    }

    private static List<TextLine> Body(List<TextLine> table) => table.SkipWhile(l => l.IsTableHeader).ToList();

    /// <summary>The rows of a table in one column, where the other one has something in the font of tables beside it.</summary>
    private static List<TextLine> InColumn(BfrdText text, int page, int column, string title) => Body(text.Lines(page, page).Where(l => l.Column == column && l.IsTable).SkipWhile(l => l.Text != title).ToList()).TakeWhile(l => !l.IsTableHeader).ToList();

    /// <summary>The things in one table, which may go on in another column. A row with only a name is that of the group under it, whose rows stand further in.</summary>
    private static List<Item> Items(int columns, params List<TextLine>[] parts)
    {
        var items = new List<Item>();
        var (group, inset) = (string.Empty, 0.0);
        foreach (var (indent, cells) in parts.SelectMany(BfrdText.Rows))
        {
            if (cells.Count != columns) throw new PdfImportException($"The row \"{string.Join(" | ", cells)}\" has {cells.Count} cells, not {columns}.");
            if (cells.Skip(1).All(c => c.Length == 0))
            {
                (group, inset) = (cells[0], indent);
                continue;
            }

            if (indent < inset + 3.5) group = string.Empty;
            var name = Regex.Match(cells[0], @"^(.+?)(?: \((.+)\))?$");
            items.Add(new Item(group, name.Groups[1].Value, name.Groups[2].Value, cells));
        }

        return items;
    }

    /// <summary>The paragraphs that start with the name of what they are about: "Acid. As an action…". What follows without a name goes on with the last one.</summary>
    private static Dictionary<string, string> RunIns(List<TextLine> lines)
    {
        var found = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (_, own) in Sections(lines.Where(l => !l.IsTable && !l.IsSidebar && !l.Is("ModestoCondensed-Bold", 12)).ToList(), l => !l.IsBody))
        {
            List<string>? open = null;
            foreach (var block in BfrdText.Blocks(own))
            {
                if (Labelled(block, '.') is { } named && !block.StartsWith("- ", StringComparison.Ordinal))
                {
                    // "Poison, Basic (Injury)": how the poison is given is a word of its rules.
                    var label = Regex.Match(named.Label, @"^(.+?)(?: \((.+)\))?$");
                    open = [label.Groups[2].Value is { Length: > 0 } kind ? $"*{kind}.* {named.Text}" : named.Text];

                    // The word a weapon's property and a thing share ("Magazine") is the thing's in the later of the two.
                    found[label.Groups[1].Value] = open;
                }
                else
                {
                    open?.Add(block);
                }
            }
        }

        return found.ToDictionary(f => f.Key, f => BfrdText.Join(f.Value), StringComparer.OrdinalIgnoreCase);
    }

    private static ContentEntry Thing(string category, Item item, string cost, string weight, string description, params string[] tags)
    {
        var properties = new Dictionary<string, object> { ["category"] = category, ["cost"] = item.Unit.Length > 0 ? $"{cost} ({item.Unit})" : cost };
        if (Weight(weight) is { } pounds) properties["weight"] = pounds;
        var entry = Entry("equipment", Said(item.Name), description, properties);
        entry.Tags.AddRange(tags.Length > 0 ? tags : [category.ToLowerInvariant()]);
        return entry;
    }

    /// <summary>"Crossbow, light" as it is said, and with capitals: "Light Crossbow".</summary>
    private static string Said(string printed) => BfrdText.TitleCase((printed.Split(", ") is [var kind, var which] ? $"{which} {kind}" : printed).ToUpperInvariant());

    /// <summary>"1 1/2 lb." as a number, or null for a dash.</summary>
    private static double? Weight(string printed)
    {
        if (printed is "—" or "") return null;
        var match = Regex.Match(printed, @"^(?:([\d,]+)(?: |$|(?= lb)))?(?:(\d)/(\d) )?lb\.");
        if (!match.Success) throw new PdfImportException($"\"{printed}\" is no weight.");
        return (match.Groups[1].Success ? Number(match.Groups[1].Value) : 0) + (match.Groups[2].Success ? (double)Number(match.Groups[2].Value) / Number(match.Groups[3].Value) : 0);
    }

    private static List<object> Words(string cell) => cell == "—" ? [] : Regex.Split(cell, @", (?![^(]*\))").Select(object (w) => w).ToList();

    // ---- Weapons and armor ----

    private static IEnumerable<ContentEntry> ReadWeapons(List<Item> items, Dictionary<string, string> labels, Dictionary<string, string> options, bool firearms)
    {
        foreach (var item in items)
        {
            var kind = item.Group.Split(' '); // Simple Melee Weapons
            if (kind.Length != 3) throw new PdfImportException($"{item.Name}: \"{item.Group}\" is no kind of weapon.");
            var (training, range) = (kind[0].ToLowerInvariant(), kind[1].ToLowerInvariant());
            var damage = Regex.Match(item.Cells[2], @"^(\d+(?:d\d+)?)(?:/(\d+d\d+))? (\w+)$");
            if (!damage.Success) throw new PdfImportException($"{item.Name}: \"{item.Cells[2]}\" is no damage.");

            var properties = Words(item.Cells[5]);
            bool Has(string property) => properties.Cast<string>().Any(p => p.StartsWith(property, StringComparison.Ordinal));
            var learned = Words(item.Cells[4]);

            var parts = new List<string>();
            if (labels.TryGetValue(item.Name, out var words)) parts.Add(words);
            if (Has("Special")) parts.Add(labels["Special"].Replace($"*{item.Name}.* ", ""));
            parts.AddRange(learned.Cast<string>().Select(o => $"**{o}.** {options[o]}"));

            List<string> tags = ["weapons", $"{training} weapons", $"{range} weapons", $"{training} {range} weapons"];
            if (training == "martial" && Has("Finesse")) tags.Add("martial weapons with the finesse property"); // as the classes that know them say it
            if (firearms) tags.Add("firearms");

            var entry = Thing(item.Group, item, item.Cells[1], item.Cells[3], BfrdText.Join(parts), [.. tags]);
            entry.Properties["damage"] = item.Cells[2];
            if (properties.Count > 0) entry.Properties["properties"] = properties;
            if (learned.Count > 0) entry.Properties["weaponOptions"] = learned;

            // One firearm hits everything in a cone, and rolls no attack.
            if (!Has("Ammunition (see"))
            {
                var use = new Dictionary<string, object>
                {
                    ["attack"] = range,
                    ["abilities"] = Has("Finesse") ? new List<object> { "str", "dex" } : new List<object> { range == "melee" ? "str" : "dex" },
                    ["damage"] = damage.Groups[1].Value,
                    ["damageType"] = char.ToUpperInvariant(damage.Groups[3].Value[0]) + damage.Groups[3].Value[1..]
                };
                if (damage.Groups[2].Success) use["alternatives"] = new Dictionary<string, object> { ["two-handed"] = damage.Groups[2].Value };
                entry.Properties["use"] = use;
            }

            yield return entry;
        }
    }

    private static ContentEntry ReadArmor(Item item, Dictionary<string, string> labels)
    {
        var type = item.Group.Split(' ')[0].ToLowerInvariant();
        var named = ArmorByMaterial.Contains(item.Name) ? item with { Name = $"{item.Name} armor" } : item;
        var entry = Thing("Armor", named, item.Cells[1], item.Cells[3], labels[item.Name], "armor", type == "shield" ? "shields" : $"{type} armor");
        var properties = entry.Properties;
        properties["armorClass"] = item.Cells[2];
        properties["armorType"] = type;
        if (type == "shield")
        {
            properties["armorClassBonus"] = Number(item.Cells[2]);
            return entry;
        }

        var armorClass = Regex.Match(item.Cells[2], @"^(\d+)( \+ DEX modifier(?: \(max (\d)\))?)?$");
        if (!armorClass.Success) throw new PdfImportException($"{item.Name}: \"{item.Cells[2]}\" is no armor class.");
        properties["armorBase"] = Number(armorClass.Groups[1].Value);
        if (!armorClass.Groups[2].Success) properties["armorDexCap"] = 0L;
        else if (armorClass.Groups[3].Success) properties["armorDexCap"] = Number(armorClass.Groups[3].Value);

        // The note says that the GM may call padded armor natural.
        var traits = Words(item.Cells[4].Replace(" *", ""));
        if (traits.Count > 0) properties["properties"] = traits;
        if (Regex.Match(item.Cells[4], @"Cumbersome \(STR (\d+)\)") is { Success: true } strength) properties["strength"] = Number(strength.Groups[1].Value);
        if (item.Cells[4].Contains("Noisy", StringComparison.Ordinal)) properties["stealth"] = true;
        return entry;
    }

    // ---- Gear, packs and tools ----

    private static IEnumerable<ContentEntry> ReadGear(BfrdText text, Dictionary<string, string> labels)
    {
        var page = text.Lines(95, 95).ToLookup(l => l.Column);
        var items = Items(3, Body(page[0].ToList()), page[1].ToList());
        var powder = Items(3, InColumn(text, 103, 0, "SPECIAL GEAR")).Select(i => OfGunpowder.Contains(i.Name) ? i with { Name = $"{i.Name} of gunpowder" } : i with { Name = Regex.Replace(i.Name, "s$", "") });

        var capacity = BfrdText.Table(text.Lines(94, 94).Where(l => l.IsTable && l.Column == 1).TakeWhile(l => !l.Text.Contains("Pack (", StringComparison.Ordinal)).ToList()).Rows.Skip(1).ToList();
        foreach (var item in items.Concat(powder))
        {
            var words = item.Name.EndsWith(" of gunpowder", StringComparison.Ordinal) ? labels["Gunpowder"] : labels.GetValueOrDefault(item.Name) ?? labels.GetValueOrDefault(item.Name.Split(", ")[0]) ?? string.Empty;
            if (item.Group == "Containers")
            {
                var row = capacity.Single(r => r[0].Contains(item.Name.Split([' ', ','])[0], StringComparison.OrdinalIgnoreCase));
                words = $"{words}\n\n**Capacity:** {row[1]}, or {row[2].TrimEnd(',')}".Trim();
            }

            yield return Thing(item.Group.Length > 0 ? Said(item.Group) : "Adventuring Gear", item, item.Cells[1], item.Cells[2], words);
        }
    }

    /// <summary>"Burglar’s Pack (16 gp). Backpack, …": a sidebar that goes on in the second column, in the font of tables there.</summary>
    private static IEnumerable<ContentEntry> ReadPacks(List<TextLine> page)
    {
        static bool IsPack(TextLine line) => Regex.IsMatch(line.Text, @"^\w+’s Pack \(");
        var columns = page.Where(l => l.Font.StartsWith("SegoeUI-Semi", StringComparison.Ordinal)).GroupBy(l => l.Column).SelectMany(c => c.SkipWhile(l => !IsPack(l))).ToList();
        foreach (var (heading, more) in Sections(columns, IsPack))
        {
            var match = Regex.Match(string.Join(' ', more.Select(l => l.Text).Prepend(heading)), @"^(.+? Pack) \((.+?)\)\. (.+)$");
            yield return Thing("Equipment Packs", new Item("", match.Groups[1].Value, "", []), match.Groups[2].Value, "—", match.Groups[3].Value);
        }
    }

    private static IEnumerable<ContentEntry> ReadTools(BfrdText text)
    {
        var lines = text.Lines(97, 99).SkipWhile(l => l.Text != "TOOLS").ToList();
        var words = Sections(lines.Where(l => !l.IsTable).ToList(), l => l.Is("SegoeUI-Semibold", 9)).ToDictionary(s => BfrdText.TitleCase(s.Heading), s => BfrdText.Join(BfrdText.Blocks(s.Lines)), StringComparer.OrdinalIgnoreCase);
        foreach (var item in Items(3, Body(text.TableLines(99, "TOOLS"))))
        {
            var kind = item.Group.Length > 0 ? BfrdText.TitleCase(item.Group.TrimEnd('s').ToUpperInvariant()) : item.Name;
            yield return Thing(item.Group.Length > 0 ? $"{kind}s" : "Tools", item, item.Cells[1], item.Cells[2], words[kind]);
        }
    }

    // ---- Mounts, siege weapons and vehicles ----

    private static IEnumerable<ContentEntry> ReadMounts(BfrdText text, Dictionary<string, string> labels)
    {
        foreach (var item in Items(4, InColumn(text, 100, 0, "MOUNTS"))) yield return Thing("Mounts", item, item.Cells[1], "—", $"**Speed:** {item.Cells[2]}\n\n**Carrying Capacity:** {item.Cells[3]}");

        // Barding costs what the armor does, times four; a stable is a service.
        yield return Thing("Mount Gear", new Item("", "Barding", "", []), "4 × the armor’s", "—", labels["Barding"]);
        foreach (var item in Items(3, InColumn(text, 100, 0, "MOUNT GEAR AND EXPENSES").Where(l => !Regex.IsMatch(l.Text, @"^\s*(Barding|Stabling)")).ToList()))
        {
            yield return Thing(item.Group.Length > 0 ? item.Group : "Mount Gear", item, item.Cells[1], item.Cells[2], item.Group.Length > 0 ? labels[item.Group] : labels.GetValueOrDefault(item.Name) ?? "");
        }
    }

    /// <summary>The lines of a stat block above its text, one below the other.</summary>
    private static string Stats(IEnumerable<TextLine> lines) => string.Join("  \n", lines.Select(l => BfrdText.Inline([l])));

    private static string AbilityTable(TextLine names, TextLine numbers) =>
        $"| {string.Join(" | ", names.Words.Select(w => w.Text))} |\n|---|---|---|---|---|---|\n| {string.Join(" | ", numbers.Words.Select(w => w.Text))} |";

    private static IEnumerable<ContentEntry> ReadSiegeWeapons(BfrdText text)
    {
        var items = Items(2, InColumn(text, 103, 1, "SIEGE WEAPON BASE COST"));
        var blocks = Sections(text.Lines(104, 105).TakeWhile(l => l.Text != "Vehicles").ToList(), l => items.Any(i => i.Name == l.Text)).ToDictionary(s => s.Heading, s => s.Lines);
        foreach (var item in items)
        {
            var own = blocks[item.Name];
            var stats = own.TakeWhile(l => l.Words[0].Marks.Length > 0).ToList();

            // Neither the bullets nor every attack is indented here as in the rest of the document.
            var bullets = own.FindIndex(l => l.IsBullet);
            var words = own.Select((l, i) => l.IsBullet ? l : bullets >= 0 && i > bullets ? l with { Indent = 10 } : l.Words[0].Marks == "**" ? l with { Indent = 5 } : l).Skip(stats.Count).ToList();
            yield return Thing("Siege Weapons", item with { Unit = "" }, item.Cells[1], "—", $"{Stats(stats)}\n\n{BfrdText.Join(BfrdText.Blocks(words))}");
        }
    }

    private static IEnumerable<ContentEntry> ReadVehicles(BfrdText text)
    {
        var lines = text.Lines(106, 107).SkipWhile(l => l.Text != "VEHICLE DESCRIPTIONS").TakeWhile(l => l.Text != "Magic Items").Where(l => !l.IsTable).ToList();
        var blocks = Sections(lines, l => l.Is("SegoeUI-Semibold", 9)).ToDictionary(s => s.Heading, s => s.Lines, StringComparer.OrdinalIgnoreCase);
        foreach (var item in Items(3, InColumn(text, 106, 1, "VEHICLE BASE COST")))
        {
            // Introduction, name, facts, abilities (a row of names and one of numbers), traits, actions.
            var own = blocks[item.Name];
            var name = own.FindIndex(l => l.Is("SegoeUIBlack", 9));
            var abilities = own.FindIndex(l => l.Text == AbilityRow);
            var actions = own.FindIndex(l => l.Text == "ACTIONS");
            var parts = BfrdText.Blocks(own.Take(name).ToList());
            parts.Add(Stats(own.Skip(name + 1).Take(abilities - name - 1)));
            parts.Add(AbilityTable(own[abilities], own[abilities + 1]));
            parts.AddRange(BfrdText.Blocks(own.Skip(abilities + 2).Take(actions - abilities - 2).ToList(), hanging: true));
            parts.Add("**Actions**");
            parts.AddRange(BfrdText.Blocks(own.Skip(actions + 1).ToList(), hanging: true));

            // The keelboat has two prices: with and without its ballista.
            yield return Thing("Vehicles", item with { Name = item.Unit.Length > 0 ? $"{item.Name} ({item.Unit})" : item.Name, Unit = "" }, item.Cells[1], "—", BfrdText.Join(parts), "vehicles", item.Group.ToLowerInvariant());
        }
    }
}
