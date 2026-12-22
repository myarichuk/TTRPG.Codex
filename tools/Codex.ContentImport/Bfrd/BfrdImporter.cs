using System.Globalization;
using System.Text.RegularExpressions;
using Codex.ContentImport.Pdf;
using Codex.Core;
using Codex.Plugin.Abstractions;
using Codex.Rules.Models;
using Codex.Rules.Systems;
using UglyToad.PdfPig;

namespace Codex.ContentImport.Bfrd;

/// <summary>
/// Converts the Black Flag Reference Document into a content pack for the <c>bfrd</c> system. Text comes from the PDF; the rules that a sheet
/// calculates with, and that the document only has as prose, come from the hand-reviewed <c>bfrd-overlay.yaml</c>.
///
/// Only a first part is written so far (<see cref="Classes"/> and the lists under it), but every spell and every creature of the document is read
/// on each run, so a page the reader cannot make sense of stops the import before that page is needed.
/// </summary>
public sealed partial class BfrdImporter(byte[] pdf)
{
    public const string SystemId = "bfrd";
    public const string PackId = "bfrd-1.2";

    /// <summary>The classes to write, with their pages and the subclasses to take.</summary>
    private static readonly (string Name, int From, int To, string[] Subclasses)[] Classes = [("Fighter", 24, 27, ["Weapon Master"]), ("Wizard", 73, 77, ["Battle Mage"])];

    private static readonly string[] Lineages = ["Dwarf", "Human"];
    private static readonly string[] Heritages = ["Cosmopolitan", "Cottage"];

    /// <summary>The source of magic of the classes above: no one else can cast the other spells yet.</summary>
    private const string Source = "Arcane";

    /// <summary>One of each kind a table meets early, and two that use every part of a stat block.</summary>
    private static readonly string[] Creatures = ["Aboleth", "Bandit", "Ghost", "Goblin", "Mage", "Ogre", "Owlbear", "Skeleton", "Wolf", "Young Black Dragon"];

    private const string Attribution =
        "This work includes material taken from the Black Flag Reference Document 1.2 (“BFRD 1.2”) by Kobold Press and available at https://koboldpress.com/Black-Flag-Roleplaying. The BFRD 1.2 is licensed under the Creative Commons Attribution 4.0 International License available at https://creativecommons.org/licenses/by/4.0/legalcode. Black Flag Roleplaying Reference Document v1.2, © Open Design LLC d/b/a Kobold Press";

    public async Task<ImportResult> ImportAsync(string outputDirectory)
    {
        var systemPath = FindSystemYaml(outputDirectory) ?? throw new InvalidDataException($"No {SystemDefinitionLoader.FileName} above '{outputDirectory}': the pack goes into its system's packs folder.");
        var system = SystemDefinitionLoader.Load(systemPath);
        var entries = Read(system);

        if (Directory.Exists(outputDirectory)) Directory.Delete(outputDirectory, recursive: true);

        await new ContentPackExporter().ExportToDirectoryAsync(Manifest(), Array.Empty<AbilityDefinition>(), Array.Empty<ActorDefinition>(), Array.Empty<LocationDefinition>(), outputDirectory, entries, system);
        return new ImportResult(entries.Count, entries.GroupBy(e => e.Type).ToDictionary(g => g.Key, g => g.Count()));
    }

    /// <summary>The entries of the pack.</summary>
    public List<ContentEntry> Read(SystemDefinition system)
    {
        using var document = PdfDocument.Open(pdf);
        var text = new BfrdText(document);
        var skills = system.SheetRules!.Skills!.List.ToDictionary(s => s.Label, s => s.Key, StringComparer.OrdinalIgnoreCase);

        var entries = new List<ContentEntry>();
        foreach (var (name, from, to, subclasses) in Classes) entries.AddRange(ReadClass(text, name, from, to, subclasses, skills));
        entries.AddRange(ReadOrigins(text.Lines(78, 80), " LINEAGE TRAITS", "lineage", Lineages));
        entries.AddRange(ReadOrigins(text.Lines(78, 80), " HERITAGE", "heritage", Heritages));
        entries.AddRange(ReadBackgrounds(text.Lines(81, 81), skills));
        entries.AddRange(ReadTalents(text.Lines(81, 86)));
        entries.AddRange(Improvements());
        entries.AddRange(ReadConditions(text.Lines(413, 414)));
        entries.AddRange(ReadSpells(text.Lines(181, 257)).Where(s => ((List<object>)s.Properties["sources"]).Contains(Source)));
        entries.AddRange(Take(ReadCreatures(text, 265, 412), Creatures));

        if (new[] { "background", "talent", "condition", "spell" }.Except(entries.Select(e => e.Type)).ToList() is { Count: > 0 } missing) throw new PdfImportException($"Found no {string.Join(", ", missing)}.");

        Overlay(entries);
        foreach (var entry in entries) entry.SystemId = SystemId;

        var twice = entries.GroupBy(e => (e.Type, e.Id)).Where(g => g.Count() > 1).Select(g => $"{g.Key.Type}/{g.Key.Id}").ToList();
        return twice.Count == 0 ? entries : throw new PdfImportException($"Read more than once: {string.Join(", ", twice)}.");
    }

    private static IEnumerable<ContentEntry> Take(List<ContentEntry> entries, string[] names) =>
        names.Select(n => entries.SingleOrDefault(e => e.Name == n) ?? throw new PdfImportException($"The document has no \"{n}\"."));

    /// <summary>Puts the hand-reviewed rules on the entries they name.</summary>
    private static void Overlay(List<ContentEntry> entries)
    {
        using var stream = typeof(BfrdImporter).Assembly.GetManifestResourceStream("bfrd-overlay.yaml")!;
        using var reader = new StreamReader(stream);
        foreach (var (type, ids) in YamlData.Parse(reader.ReadToEnd()))
        {
            foreach (var (id, value) in (Dictionary<string, object>)ids)
            {
                var entry = entries.SingleOrDefault(e => e.Type == type && e.Id == id) ?? throw new PdfImportException($"bfrd-overlay.yaml names {type}/{id}, which the import does not write.");
                foreach (var (key, data) in (Dictionary<string, object>)value)
                {
                    if (key != "rows")
                    {
                        entry.Properties[key] = data;
                        continue;
                    }

                    var rows = (List<object>)(entry.Properties.GetValueOrDefault("features") ?? entry.Properties["traits"]);
                    foreach (var (name, extra) in (Dictionary<string, object>)data)
                    {
                        var row = rows.Cast<Dictionary<string, object>>().SingleOrDefault(r => name.Equals(r["name"]))
                            ?? throw new PdfImportException($"bfrd-overlay.yaml names \"{name}\" of {type}/{id}, which has no such row.");
                        foreach (var (k, v) in (Dictionary<string, object>)extra) row[k] = v;
                    }
                }
            }
        }
    }

    // ---- Shared by the readers ----

    private static ContentEntry Entry(string type, string name, string description, Dictionary<string, object>? properties = null) =>
        new() { Id = Slug(name), Type = type, Name = name, Description = description, Properties = properties ?? new Dictionary<string, object>() };

    public static string Slug(string name) => Regex.Replace(name.ToLowerInvariant().Replace("’", "").Replace("'", ""), "[^a-z0-9]+", "-").Trim('-');

    /// <summary>The lines cut at each heading, with the heading's text. Lines before the first one are left out.</summary>
    private static List<(string Heading, List<TextLine> Lines)> Sections(IReadOnlyList<TextLine> lines, Func<TextLine, bool> isHeading)
    {
        var sections = new List<(string, List<TextLine>)>();
        for (var i = 0; i < lines.Count; i++)
        {
            if (isHeading(lines[i]) && !BfrdText.IsSidebarHeading(lines, i)) sections.Add((lines[i].Text, []));
            else if (sections.Count > 0) sections[^1].Item2.Add(lines[i]);
        }

        return sections;
    }

    /// <summary>"**Range:** 60 feet" as its label and its text, or null for a paragraph without a label.</summary>
    private static (string Label, string Text)? Labelled(string block, char end = ':')
    {
        var match = Regex.Match(block, $@"^(?:- )?\*\*([^*]+?){Regex.Escape(end.ToString())}\*\*\s*(.*)$", RegexOptions.Singleline);
        return match.Success ? (match.Groups[1].Value, match.Groups[2].Value) : null;
    }

    /// <summary>"Choose two from Arcana, History, or Religion." as a choice of skills on the sheet.</summary>
    private static List<object> SkillChoice(string text, string id, IReadOnlyDictionary<string, string> skills)
    {
        var match = Regex.Match(text, @"^Choose (one|two|three|four) from (.+?)\.?$");
        if (!match.Success) throw new PdfImportException($"\"{text}\" is no choice of skills.");

        return
        [
            new Dictionary<string, object>
            {
                ["to"] = "skills",
                ["choice"] = id,
                ["choose"] = (long)(Array.IndexOf(new[] { "one", "two", "three", "four" }, match.Groups[1].Value) + 1),
                ["from"] = Names(match.Groups[2].Value).Select(object (n) => skills.GetValueOrDefault(n) ?? throw new PdfImportException($"\"{n}\" is no skill of the system.")).ToList()
            }
        ];
    }

    /// <summary>"Arcana, History, or Religion" as its three names.</summary>
    private static IEnumerable<string> Names(string list) => Regex.Split(list, @",\s*(?:and |or )?|\s+(?:and|or)\s+").Select(n => n.Trim()).Where(n => n.Length > 0);

    private static Dictionary<string, object> Row(string name, string description) => new() { ["name"] = name, ["description"] = description };

    private static long Number(string text) => long.Parse(text.Replace(",", "").Replace('−', '-').Replace('–', '-'), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);

    private static string? FindSystemYaml(string outputDirectory)
    {
        for (var dir = new DirectoryInfo(Path.GetFullPath(outputDirectory)); dir != null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, SystemDefinitionLoader.FileName);
            if (File.Exists(candidate)) return candidate;
        }

        return null;
    }

    private static PackManifest Manifest() => new()
    {
        Id = PackId,
        Name = "Black Flag Reference Document 1.2",
        Version = "1.2.0",
        SystemId = SystemId,
        Kind = "rules",
        Description = "A first part of the Black Flag Reference Document 1.2: the fighter and the wizard with one subclass each, two lineages, two heritages, the backgrounds and talents, the Arcane spells and rituals, the conditions and ten creatures.",
        Authors = { "Kobold Press (the reference document)", "TTRPG.Codex project (conversion)" },
        License = new LicenseInfo
        {
            Name = "CC-BY-4.0",
            Url = "https://creativecommons.org/licenses/by/4.0/legalcode",
            SourceUrl = "https://koboldpress.com/Black-Flag-Roleplaying",
            Attribution = Attribution,
            Modified = true,
            Notices =
            {
                "This work includes material taken from the System Reference Document 5.1 (“SRD 5.1”) by Wizards of the Coast LLC and available at https://dnd.wizards.com/resources/systems-reference-document. The SRD 5.1 is licensed under the Creative Commons Attribution 4.0 International License available at https://creativecommons.org/licenses/by/4.0/legalcode.",
                "Modified from the original: the text is split into entries, line breaks and page furniture are removed, and some rules are repeated as data beside their text. No rules were intentionally changed.",
                "Not affiliated with or endorsed by Kobold Press or Wizards of the Coast."
            }
        }
    };
}
