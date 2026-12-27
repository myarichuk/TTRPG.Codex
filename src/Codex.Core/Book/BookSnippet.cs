using System.Text.RegularExpressions;

namespace Codex.Core.Book;

/// <summary>
/// One thing a GM can write in a book (docs/BOOK_EXPORT.md 66): the cheat sheet shows it, the snippet buttons and Insert write it, and the editor's
/// suggestions offer its words. The blocks every theme prints are <see cref="Common"/>; a theme lists its own in <see cref="BookTheme.Snippets"/>.
/// </summary>
/// <param name="Id">Its name in the strings (<c>Campaign.Book.Cheats.Name.…</c>) and in tests.</param>
/// <param name="Markup">What is written: <c>{text}</c>, <c>{title}</c> and the like are placeholder words in the GM's language (what was selected
/// takes the place of <c>{text}</c>), and <c>{word}</c> is the one picked of <paramref name="Words"/>.</param>
public sealed partial record BookSnippet(string Id, string Markup)
{
    /// <summary>The words that may stand for <c>{word}</c>; the first is what is written when none is picked.</summary>
    public IReadOnlyList<string> Words { get; init; } = [];

    /// <summary>What the example draws, where that is more than the markup; <c>{prose}</c> is a paragraph of it.</summary>
    public string? Example { get; init; }

    /// <summary>The example shows the page and not the block alone.</summary>
    public bool Page { get; init; }

    /// <summary>False for a break: there is nothing of it to see.</summary>
    public bool Drawn => !Markup.StartsWith('\\');

    /// <summary>The blocks and breaks every theme prints. A secret is the GM edition's only.</summary>
    public static IReadOnlyList<BookSnippet> Common { get; } =
    [
        new("note", "{{note\n##### {title}\n{text}\n}}"),
        new("descriptive", "{{descriptive\n{text}\n}}"),
        new("secret", "{{secret\n{text}\n}}"),
        new("monster", "{{monster,frame\n## {name}\n*{type}*\n___\n**{label}** {value}\n}}"),
        new("quote", "{{quote\n{text}\n\n{{attribution {name}}}\n}}"),
        new("table", "| {heading} | {heading} |\n|:--|:--|\n| {cell} | {cell} |"),
        new("wide", "{{wide\n{text}\n}}") { Page = true, Example = "{{wide\n{prose}\n}}\n\n{prose}\n\n\\column\n\n{prose}" },
        new("portrait", "{{portrait,{word}\n![{caption}](art:)\n}}") { Words = Shapes },
        new("place", "{{place,{word}\n![{caption}](art:)\n}}") { Words = Shapes },
        new("spot", "{{spot,{word}\n![{caption}](art:)\n}}") { Words = Shapes },
        new("stain", "{{watercolor1,top:120px,left:90px,width:300px,opacity:50%}}") { Page = true, Example = "{{watercolor1,top:120px,left:90px,width:300px,opacity:50%}}\n\n{prose}\n\n\\column\n\n{prose}" },
        new("mask", "{{imageMaskEdge1,--offset:20%,--rotation:180\n![{caption}](art:){position:absolute,top:0px,left:0px,width:100%}\n}}") { Page = true },
        new("column", "\\column"),
        new("page", "\\page")
    ];

    private static string[] Shapes => ["torn", "oval", "round"];

    /// <summary>What may be written in an edition under a theme: the theme's own first.</summary>
    public static IEnumerable<BookSnippet> For(BookTheme? theme, bool dm) => (theme?.Snippets ?? []).Concat(Common).Where(s => dm || s.Id != "secret");

    /// <summary>The block it writes and the words that may follow its name (a property such as <c>top:120px</c> is not one), for the editor's suggestions; null for a table or a break.</summary>
    public (string Name, IReadOnlyList<string> Words)? Block =>
        Head().Match(Markup) is { Success: true } m ? (m.Groups[1].Value, Words.Count > 0 ? Words : m.Groups[2].Success ? [m.Groups[2].Value] : []) : null;

    /// <summary>The markup with the placeholder words in it.</summary>
    public string Fill(string? word, IReadOnlyDictionary<string, string> words) => Fill(Markup, word, words);

    /// <summary>What the example draws: sentences of the sample book (<see cref="BookThemeSample"/>) where the markup has placeholder words.</summary>
    public string Sample(string? word, IReadOnlyDictionary<string, string> words, string language)
    {
        var w = BookThemeSample.For(language);
        var prose = $"{w.Note} {w.Descriptive} {w.Secret}";
        return Fill(Example ?? Markup, word, new Dictionary<string, string>(words) { ["title"] = w.NoteTitle, ["text"] = w.Descriptive, ["name"] = w.Name, ["prose"] = $"{prose} {prose} {prose}" });
    }

    private string Fill(string markup, string? word, IReadOnlyDictionary<string, string> words) =>
        Placeholder().Replace(markup, m => m.Groups[1].Value == "word" ? Word(word) : words.GetValueOrDefault(m.Groups[1].Value, m.Groups[1].Value));

    /// <summary>The markup for the editor, which puts the placeholder words in itself, around what is selected.</summary>
    public string Template(string? word) => Markup.Replace("{word}", Word(word), StringComparison.Ordinal);

    private string Word(string? word) => word != null && Words.Contains(word) ? word : Words.Count > 0 ? Words[0] : string.Empty;

    [GeneratedRegex(@"\A\{\{([\w-]+)(?:,([\w-]+)(?![\w:-]))?", RegexOptions.CultureInvariant)]
    private static partial Regex Head();

    [GeneratedRegex(@"\{(\w+)\}", RegexOptions.CultureInvariant)]
    private static partial Regex Placeholder();
}
