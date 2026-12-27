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

    public static readonly IReadOnlyList<string> All = [World, OneShot, Classic];

    /// <summary>A stored or posted name as one of <see cref="All"/>, or null for anything else (nothing chosen, or a template of a newer version).</summary>
    public static string? Known(string? template) => All.FirstOrDefault(t => t == template);

    /// <summary>What a campaign's setting comes to: the template it names, or the World book when it is left automatic.</summary>
    public static string Resolve(string? campaign) => Known(campaign) ?? World;
}
