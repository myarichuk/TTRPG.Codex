using Codex.Core.Book;
using Codex.Localization;

namespace Codex.Tests;

/// <summary>What a GM can write in a book (docs/BOOK_EXPORT.md 66): one list for the cheat sheet, the snippet buttons, the suggestions and the comment.</summary>
public class BookSnippetTests
{
    [Theory]
    [InlineData("en")]
    [InlineData("ru")]
    [InlineData("he")]
    public void EverySnippet_IsNamedAndExplained_AndIsInTheComment(string language)
    {
        var strings = Localizer.For(language);
        foreach (var theme in BookDraftThemes.All)
        {
            var sheet = BookCheatSheet.For(theme.Id, language, true);
            Assert.Equal(theme.Snippets.Count > 0, sheet.Length > 0);
            foreach (var snippet in BookSnippet.For(theme, true))
            {
                Assert.True(strings.Has("Campaign.Book.Cheats.Name." + snippet.Id));
                if (snippet.Block is { } block) Assert.True(strings.Has("Campaign.Book.Draft.Help.Block." + block.Name));
                foreach (var word in snippet.Block?.Words ?? []) Assert.True(strings.Has("Campaign.Book.Draft.Help.Frame." + word));
                if (sheet.Length == 0) continue;
                // A table is plain Markdown, which the comment leaves out.
                foreach (var name in snippet.Id == "table" ? [] : snippet.Block is { } b ? b.Words.Prepend(b.Name) : [snippet.Markup]) Assert.Contains(name, sheet);
            }
        }
    }

    [Fact]
    public void AVariant_IsWritten_AndOneItDoesNotHave_IsTheFirst()
    {
        var portrait = BookSnippet.Common.Single(s => s.Id == "portrait");
        Assert.StartsWith("{{portrait,oval\n![{caption}](art:)", portrait.Template("oval"));
        Assert.StartsWith("{{portrait,torn\n", portrait.Template("vine"));
        Assert.Equal("{{portrait,torn\n![Vera](art:)\n}}", portrait.Fill(null, new Dictionary<string, string> { ["caption"] = "Vera" }));
    }

    [Fact]
    public void ThePartysList_HasNoSecret() => Assert.DoesNotContain(BookSnippet.For(BookDraftThemes.Folio, false), s => s.Markup.Contains("secret"));
}
