namespace Codex.Core.Book;

/// <summary>
/// The ways a book's chapters can be laid out (docs/BOOK_EXPORT.md 57). A campaign names one, or leaves it to the app; each edition may name its
/// own. A template says which chapters there are and what stands beside what; the theme says how it looks.
/// </summary>
public static class BookTemplates
{
    /// <summary>A chapter for each region, with its quests, its people and its lore beside the places they belong to.</summary>
    public const string World = "world";

    /// <summary>A chapter for each kind of thing: the places, the lore, the pages, the cast.</summary>
    public const string Classic = "classic";

    /// <summary>A short book for one evening: what is going on, a table of the scenes, then the scenes with their people, fights and stat blocks.</summary>
    public const string OneShot = "one-shot";

    /// <summary>The campaign's own chapters in their order, each with the places, fights and quests it lists; then the world as the World book has it.</summary>
    public const string Adventure = "adventure";

    /// <summary>The campaign's mysteries first, each a chapter with its clues and suspects in tables; then the world as the World book has it.</summary>
    public const string Investigation = "investigation";

    /// <summary>The factions first, in one chapter, each with its people and what they want, hide and hold over the others; then the world as the World book has it.</summary>
    public const string Intrigue = "intrigue";

    public static readonly IReadOnlyList<string> All = [World, Adventure, Investigation, Intrigue, OneShot, Classic];

    /// <summary>A stored or posted name as one of <see cref="All"/>, or null for anything else (nothing chosen, or a template of a newer version).</summary>
    public static string? Known(string? template) => All.FirstOrDefault(t => t == template);

    /// <summary>What a setting comes to: the template it names, or, left automatic, the Adventure path for a campaign with chapters and the World
    /// book for one without. An Adventure path with no chapters is the World book.
    /// An Investigation is only ever chosen: one quest with clues does not make a campaign about solving it. Nor do factions make one about them.</summary>
    /// <param name="chapters">Whether the edition has a chapter to print: one the party may not read is none in theirs.</param>
    public static string Resolve(string? setting, bool chapters) => Known(setting) switch
    {
        null or Adventure => chapters ? Adventure : World,
        { } named => named
    };
}
