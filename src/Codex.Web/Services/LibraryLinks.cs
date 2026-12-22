namespace Codex.Web.Services;

/// <summary>The address of an entry in a campaign's Library.</summary>
public static class LibraryLinks
{
    /// <summary>The query flag that names the campaign's own entry: a homebrew entry and a pack's may have one type and id, and an address without the flag
    /// opens the pack's (or, when there is none, the homebrew one).</summary>
    public const string HomebrewFlag = "homebrew";

    /// <param name="libraryPath">The Library's own address, <c>/campaigns/{id}/library</c>.</param>
    public static string To(string libraryPath, string type, string id, bool isHomebrew) =>
        $"{libraryPath}/{Uri.EscapeDataString(type)}/{Uri.EscapeDataString(id)}{(isHomebrew ? $"?{HomebrewFlag}=1" : string.Empty)}";
}
