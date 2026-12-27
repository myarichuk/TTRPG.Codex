using Codex.Core.Book;
using Codex.Localization;
using Codex.Persistence;

namespace Codex.Web.Book;

/// <summary>
/// The one place a book is composed from a source, so the draft's generator, the art director, the leak check and a player's own book all
/// see the same chapters, with the labels in the book's language.
/// </summary>
public static class BookComposer
{
    /// <para><paramref name="system"/>: the campaign's game system, for the names of its homebrew types (the groups of the homebrew appendix).
    /// Only the headings' words depend on it: the entries, their lines and their keys are the same without it.</para>
    public static BookLabels Labels(string language, Codex.Plugin.Abstractions.SystemDefinition? system = null)
    {
        var words = Localizer.For(language);
        var types = system?.Localize(language)?.EntityTypes;
        return new BookLabels(
            Contents: words["Campaign.Book.Label.Contents"], Overview: words["Campaign.Book.Label.Overview"], Cast: words["Campaign.Book.Label.Cast"],
            Gazetteer: words["Campaign.Book.Label.Gazetteer"], Chronicle: words["Campaign.Book.Label.Chronicle"], Lore: words["Campaign.Book.Label.Lore"],
            Pages: words["Campaign.Book.Label.Pages"], Homebrew: words["Campaign.Book.Label.Homebrew"],
            Appendix: words["Campaign.Book.Label.Appendix"], AppendixLetters: words["Campaign.Book.Label.AppendixLetters"],
            Quests: words["Campaign.Book.Label.Quests"], Factions: words["Campaign.Book.Label.Factions"], People: words["Campaign.Book.Label.People"],
            Places: words["Campaign.Book.Label.Places"], OtherPages: words["Campaign.Book.Label.OtherPages"],
            Mentioned: words["Campaign.Book.Label.Mentioned"], GoingOn: words["Campaign.Book.Label.GoingOn"], Encounters: words["Campaign.Book.Label.Encounters"],
            Elsewhere: words["Campaign.Book.Label.Elsewhere"], Map: words["Campaign.Book.Label.Map"],
            Scenes: words["Campaign.Book.Label.Scenes"], Glance: words["Campaign.Book.Label.Glance"], Where: words["Campaign.Book.Label.Where"], Who: words["Campaign.Book.Label.Who"],
            Credits: words["Campaign.Book.Label.Credits"], Chapter: words["Campaign.Book.Label.Chapter"], Chapters: words["Campaign.Book.Label.Chapters"],
            ChapterGlance: words["Campaign.Book.Label.ChapterGlance"], Levels: words["Campaign.Wiki.Chapter.Levels"],
            ComesAfter: words["Campaign.Wiki.Chapter.ComesAfter"], LeadsTo: words["Campaign.Wiki.Chapter.LeadsTo"],
            Conclusions: words["Campaign.Wiki.Mystery.Conclusions"], Conclusion: words["Campaign.Wiki.Mystery.Conclusion"], Clue: words["Campaign.Wiki.Mystery.Clue"],
            Suspects: words["Campaign.Wiki.Mystery.Suspects"], Says: words["Campaign.Wiki.Mystery.Says"], InTruth: words["Campaign.Wiki.Mystery.Truth"], CluesHere: words["Campaign.Book.Label.CluesHere"],
            WhoWants: words["Campaign.Book.Label.WhoWants"], Role: words["Campaign.Book.Label.Role"], Wants: words["Campaign.Wiki.Faction.Wants"], Hides: words["Campaign.Wiki.Faction.Hides"],
            Ties: words["Campaign.Wiki.Faction.Ties"], Stands: words["Campaign.Book.Label.Stands"], HoldsOver: words["Campaign.Wiki.Faction.Holds"], FoundHere: words["Campaign.Book.Label.FoundHere"])
        {
            Introduction = contents => Introduction(words, contents),
            HomebrewType = type => types?.FirstOrDefault(t => string.Equals(t.Type, type, StringComparison.OrdinalIgnoreCase)) is { } found
                ? string.IsNullOrWhiteSpace(found.PluralLabel) ? found.Label : found.PluralLabel
                : null
        };
    }

    /// <summary>The most regions, and the most quests, the opening paragraph names one by one; more are counted.</summary>
    private const int Named = 4;

    /// <summary>What the book holds, said plainly (docs/BOOK_EXPORT.md 57): the regions by name, how many places and people, and the quests. A part
    /// the campaign has nothing of is not mentioned.</summary>
    private static string Introduction(Localizer words, BookContents book)
    {
        string All(IReadOnlyList<string> parts) =>
            parts.Count == 1 ? parts[0] : words["Campaign.Book.Intro.And", string.Join(", ", parts.Take(parts.Count - 1)), parts[^1]];
        var counts = new List<string>();
        if (book.Regions.Count > Named) counts.Add(words["Campaign.Book.Intro.Regions", book.Regions.Count]);
        if (book.Places > 0) counts.Add(words["Campaign.Book.Intro.Places", book.Places]);
        if (book.People > 0) counts.Add(words["Campaign.Book.Intro.People", book.People]);
        if (book.Quests.Count > Named) counts.Add(words["Campaign.Book.Intro.Quests", book.Quests.Count]);
        var sentences = new List<string>();
        if (book.Regions.Count is > 0 and <= Named) sentences.Add(words["Campaign.Book.Intro.Covers", All(book.Regions)]);
        if (counts.Count > 0) sentences.Add(words["Campaign.Book.Intro.Holds", All(counts)]);
        if (book.Quests.Count is > 0 and <= Named) sentences.Add(words["Campaign.Book.Intro.QuestNames", book.Quests.Count, All(book.Quests)]);
        return string.Join(' ', sentences);
    }

    public static BookDocument Compose(BookSource source, string language) => BookCompiler.Compile(source, language, Labels(language));

    /// <summary>As <see cref="Compose(BookSource, string)"/>, with the positions of the headings that can carry a picture: the draft's
    /// generator finds an entry's heading by the line recorded here, never by its text (<see cref="BookDraftWriter"/>).</summary>
    public static BookDocument Compose(BookSource source, string language, out IReadOnlyList<BookEntryPosition> entries,
        Codex.Plugin.Abstractions.SystemDefinition? system = null) =>
        BookCompiler.Compile(source, language, Labels(language, system), out entries);
}
