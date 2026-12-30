using Codex.Localization;
using Codex.Plugin.Abstractions;

namespace Codex.Web.Components.Shared;

/// <summary>The name a creature or complex hazard goes by on the quick-add list and in the "added" message: the pack's translation of its entry in the reader's language, else
/// its own name. A creature joins the table under this name (<see cref="Services.CastService.CopyName"/>); a hazard's actor keeps the definition's own.</summary>
public static class QuickAddNames
{
    /// <summary>The campaign wrote it itself; a book's creature the campaign changed is still the book's.</summary>
    public static bool IsHomebrew(IActorDefinition definition) => definition.PackId.StartsWith(Codex.Persistence.HomebrewEntryDocument.PackIdPrefix, StringComparison.Ordinal);

    /// <param name="type">The entry type the definition is stored under (the creature type, or the hazard type), or null when the system has none.</param>
    /// <param name="homebrew">A homebrew entry has no translation, so its own name stands.</param>
    public static string Shown(IContentRegistry registry, Localizer l, IActorDefinition definition, string? type, bool homebrew = false)
    {
        if (l.IsEnglish || homebrew || type == null) return definition.Name;
        var entry = registry.GetEntry(definition.SystemId, type, definition.Id);
        var shown = entry == null ? null : registry.Localize(entry, l.Culture.Name)?.Name;
        return string.IsNullOrWhiteSpace(shown) ? definition.Name : shown;
    }
}
