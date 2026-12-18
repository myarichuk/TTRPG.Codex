using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Web.Components.Shared;

namespace Codex.Web.Services;

/// <summary>One item of a place's or encounter's list of conditions (docs/CAMPAIGN_CONDITIONS_DESIGN.md, 6.1) as the merged definition reads it now. <see cref="Stored"/> is the item as stored
/// (a rules name, or <c>homebrew:&lt;EntryId&gt;</c>); <see cref="Shown"/> is what the reader sees (a campaign condition by its current name, a book condition in the reader's language, and for
/// one that no longer resolves what is left of it); <see cref="RulesName"/> is the name the rules and the table's commands use, null when it no longer resolves.</summary>
public sealed record ListedCondition(string Stored, string Shown, bool Resolves, bool Campaign, string? RulesName);

/// <summary>
/// The lists of conditions a place or a prepared encounter carries, read and written against the campaign's merged definition: a book condition is stored by its rules name, a campaign condition
/// as <c>homebrew:&lt;EntryId&gt;</c>, never by its name (which a rename changes). One resolver for the editors, the world builder's card and the table's "Suggested here" row. Plain data in and
/// out, so each rule is tested without a page.
/// </summary>
public static class ConditionLists
{
    /// <summary>The most conditions one list holds: a suggestion row is a handful of buttons, not a catalogue.</summary>
    public const int MaxItems = 24;

    private static IEnumerable<PickOption> BookOptions(SystemDefinition system) =>
        ConditionLines.Options(system, null, string.Empty, (shown, _) => shown).Where(o => !o.Campaign);

    /// <summary>What a stored item names in <paramref name="system"/> now. An item that names nothing (a book condition the system no longer has, a campaign condition that was deleted or left out of
    /// the merge) does not resolve: it shows what is left of it and says so.</summary>
    public static ListedCondition Resolve(SystemDefinition? system, string stored)
    {
        var item = (stored ?? string.Empty).Trim();
        if (CampaignConditions.ListEntryId(item) is { } id)
        {
            var found = system?.CampaignConditions.FirstOrDefault(c => CampaignConditions.SameId(c.EntryId, id));
            return found == null ? new ListedCondition(item, id, false, true, null) : new ListedCondition(item, found.Name, true, true, found.Name);
        }

        var book = system == null ? null : BookOptions(system).FirstOrDefault(o => string.Equals(o.Name, item, StringComparison.OrdinalIgnoreCase));
        return book == null ? new ListedCondition(item, item, false, false, null) : new ListedCondition(item, book.Shown, true, false, book.Name);
    }

    /// <summary>The list item for a condition the reader typed or picked (<see cref="ConditionLines.Canonical"/> finds the rules name behind a name in their language): the rules name of a book
    /// condition or spell effect, or <c>homebrew:&lt;EntryId&gt;</c> for a campaign condition; null when it names neither (free text is not a list item).</summary>
    public static string? Item(SystemDefinition? system, string typed)
    {
        if (system == null || string.IsNullOrWhiteSpace(typed)) return null;
        var name = ConditionLines.Canonical(system, typed);
        if (system.CampaignConditions.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase)) is { } campaign) return CampaignConditions.ListReference(campaign.EntryId);
        return BookOptions(system).FirstOrDefault(o => string.Equals(o.Name, name, StringComparison.OrdinalIgnoreCase))?.Name;
    }

    /// <summary>The list as it is stored: trimmed, without blanks or repeats (without regard to case), at most <see cref="MaxItems"/>, in the order given.</summary>
    public static List<string> Tidy(IEnumerable<string?>? items, int max = MaxItems) =>
        (items ?? Array.Empty<string?>()).Select(i => i?.Trim() ?? string.Empty).Where(i => i.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Take(max).ToList();

    /// <summary>A stored list in words for the model and for the review card ("was: ..."): each item as the reader sees it, with the key the model writes it by (<c>existing:homebrew:condition/&lt;id&gt;</c> for
    /// a campaign condition, the rules name for a book one), and an item that names nothing now said so. Empty text for an empty list.</summary>
    public static string Describe(SystemDefinition? system, IEnumerable<string>? stored)
    {
        var type = system == null ? null : CampaignConditions.TypeOf(system)?.Type;
        return string.Join(", ", (stored ?? Array.Empty<string>()).Select(item =>
        {
            var r = Resolve(system, item);
            if (!r.Resolves) return $"{r.Shown} (no longer in the rules)";
            return r.Campaign ? $"{r.Shown} (existing:homebrew:{type ?? "condition"}/{CampaignConditions.ListEntryId(r.Stored)})"
                : string.Equals(r.Shown, r.RulesName, StringComparison.Ordinal) ? r.Shown : $"{r.Shown} ({r.RulesName})";
        }));
    }

    /// <summary>Whether a list holds the campaign condition with this entry id.</summary>
    public static bool Lists(IEnumerable<string>? items, string entryId) =>
        items != null && items.Any(i => string.Equals(i, CampaignConditions.ListReference(entryId), StringComparison.OrdinalIgnoreCase));
}
