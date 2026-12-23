using Codex.Localization;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Runtime;

namespace Codex.Web.Services;

/// <summary>What the campaign's GM says about Library entries for its characters (<see cref="CampaignDocument.EntryWords"/>), as the pickers of a
/// character's sheet read it. Handed down by a player character's sheet; a picker anywhere else has none and shows its entries plainly.</summary>
public sealed class GmWords(CampaignDocument campaign, bool isGm)
{
    public EntryWord? On(string? type, string? id) => campaign.WordOn(type, id);

    /// <summary>Whether this reader may not take the entry: it is off limits, and they are not the GM.</summary>
    public bool Refuses(string? type, string? id) => !isGm && On(type, id) is { OffLimits: true };

    /// <summary>For sorting: what the GM recommends comes first and what is off limits last.</summary>
    public int Rank(string? type, string? id) => On(type, id) switch { null => 1, { OffLimits: true } => 2, _ => 0 };

    /// <summary>An entry's name in a plain list, where a badge has no room.</summary>
    public string Named(Localizer l, string? type, string? id, string? name) =>
        On(type, id) is { } word ? l[word.OffLimits ? "Library.Word.OffLimitsNamed" : "Library.Word.RecommendedNamed", name] : name ?? string.Empty;

    /// <summary>Whether characters pick entries of this type, so the GM may say a word on one.</summary>
    public static bool IsPickedByCharacters(SystemDefinition? system, string type)
    {
        bool Same(string? other) => string.Equals(other, type, StringComparison.OrdinalIgnoreCase);
        return system != null && (system.ActorFields.Any(f => f.Type == FieldType.EntityReference && Same(f.TargetEntityType))
            || system.SheetRules is { } rules && (rules.Lists.Any(l => Same(l.TargetEntityType)) || rules.Inventory?.Types.Any(Same) == true));
    }
}

/// <summary>The entries of <paramref name="inner"/> without those the GM put off limits, for a character the AI drafts. One already held still resolves.</summary>
public sealed class WithoutOffLimits(IEntryResolver inner, CampaignDocument campaign) : IEntryResolver
{
    public ContentEntry? Resolve(string type, string id) => inner.Resolve(type, id);
    public IEnumerable<ContentEntry> Candidates(string type) => inner.Candidates(type).Where(e => campaign.WordOn(e.Type, e.Id) is not { OffLimits: true });
    public IReadOnlySet<string> RulesOff => inner.RulesOff;
}
