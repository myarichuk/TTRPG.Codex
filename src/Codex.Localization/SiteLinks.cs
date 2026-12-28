using System.Globalization;

namespace Codex.Localization;

/// <summary>Pages of the website (<c>site/</c>), in the reader's language: English is at its root.</summary>
public static class SiteLinks
{
    private const string Root = "https://myarichuk.github.io/TTRPG.Codex/";

    /// <summary>What a release changed: its page on GitHub, in English.</summary>
    public static string ReleaseNotes(string version) => $"https://github.com/myarichuk/TTRPG.Codex/releases/tag/v{version}";

    /// <summary>Where a problem, or harmful AI output, is reported to the developer.</summary>
    public const string Report = "https://github.com/myarichuk/TTRPG.Codex/issues/new";

    /// <param name="page">The page's folder: <c>guide</c>, <c>install</c>, <c>privacy</c>.</param>
    public static string Page(string page) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName is "he" or "ru"
            ? $"{Root}{CultureInfo.CurrentUICulture.TwoLetterISOLanguageName}/{page}/"
            : $"{Root}{page}/";
}
