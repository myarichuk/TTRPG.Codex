using System.Text.RegularExpressions;

namespace Codex.Core.Book;

/// <summary>
/// The comment a book opens with when its theme adds something of its own (docs/BOOK_EXPORT.md 65): the theme's additions, as its definition has
/// them (<see cref="BookTheme.Additions"/>), then the blocks and breaks every theme prints. It never prints. It is not part of what the campaign
/// writes: <see cref="Without"/> takes it off wherever a chapter is compared with the generated text, so deleting it, or writing notes in it, does
/// not make the page "edited".
/// </summary>
public static partial class BookCheatSheet
{
    /// <summary>The sheet for a theme's id, or nothing for a theme that adds nothing (or a campaign's own).
    /// <paramref name="dm"/>: the GM edition, the only one that may hold a secret block.</summary>
    public static string For(string themeId, string language, bool dm)
    {
        var primary = BookThemes.Primary(language);
        if (BookDraftThemes.Find(themeId) is not { } theme) return string.Empty;
        if (!theme.Additions.TryGetValue(primary, out var additions) && !theme.Additions.TryGetValue("en", out additions)) return string.Empty;
        var (head, common) = primary switch
        {
            "ru" => ("Шпаргалка. Этот комментарий не печатается, и его можно удалить.", $$$"""
                Блок открывается и закрывается отдельными строками:
                {{note
                Текст.
                }}
                Вместо note: descriptive (читать вслух), {{{(dm ? "secret (только у мастера), " : "")}}}monster,frame (блок характеристик), quote (цитата), wide (на обе колонки).
                Для картинки: portrait, place, spot. Форма через запятую: portrait,oval (ещё round и torn).
                Пятно краски: watercolor1 (до 12). Картинка с краем, как от кисти: imageMaskEdge1 (до 8). На странице их можно двигать мышью.
                Разрывы, отдельной строкой: \page и \column
                """),
            // Only whole Latin words among the Hebrew: braces and dots between the two directions change places on the screen.
            "he" => ("דף עזר. ההערה הזאת לא מודפסת, ואפשר למחוק אותה.", $$$"""
                תיבה נפתחת ונסגרת בשורות משלה:
                {{note
                Text.
                }}
                במקום note אפשר descriptive (להקראה), {{{(dm ? "secret (רק אצל שליט המבוך), " : "")}}}monster,frame (גיליון נתונים), quote (ציטוט), wide (לרוחב שני הטורים).
                לתמונה: portrait, place, spot. צורה אחרי פסיק: portrait,oval (וגם round, torn).
                כתם צבע: watercolor1 (עד 12). תמונה עם שוליים כמו משיכת מכחול: imageMaskEdge1 (עד 8). אפשר לגרור אותם על העמוד.
                מעברי עמוד וטור, בשורה משלהם:
                \page  \column
                """),
            _ => ("Cheat sheet. This comment never prints, and you can delete it.", $$$"""
                A box opens and closes on lines of its own:
                {{note
                Text.
                }}
                Instead of note: descriptive (read aloud), {{{(dm ? "secret (GM only), " : "")}}}monster,frame (stat block), quote, wide (across both columns).
                For a picture: portrait, place, spot. A shape goes after a comma: portrait,oval (also round and torn).
                A stain: watercolor1 (up to 12). A picture with a painted edge: imageMaskEdge1 (up to 8). Drag them on the page.
                Breaks, on a line of their own: \page and \column
                """)
        };
        return $"<!-- codex:\n{head}\n\n{additions}\n\n{common}\n-->\n\n".ReplaceLineEndings("\n");
    }

    /// <summary>The sheet at the head of a chapter's text as the GM has it, with the blank lines under it; empty when there is none.</summary>
    public static string In(string markdown) => markdown.Contains("<!-- codex:", StringComparison.Ordinal) ? Sheet().Match(markdown).Value : string.Empty;

    public static string Without(string markdown) => markdown[In(markdown).Length..];

    /// <summary>The front pages when the book goes from one theme to another: the old theme's sheet goes, the new one's comes. A sheet the GM wrote
    /// in is theirs and stays.</summary>
    public static string Changed(string markdown, string from, string to, string language, bool dm)
    {
        var mine = In(markdown);
        return mine.Length > 0 && mine.ReplaceLineEndings("\n").Trim() != For(from, language, dm).Trim() ? markdown : For(to, language, dm) + markdown[mine.Length..];
    }

    [GeneratedRegex(@"\A\s*<!-- codex:.*?-->\s*", RegexOptions.CultureInvariant | RegexOptions.Singleline, 1000)]
    private static partial Regex Sheet();
}
