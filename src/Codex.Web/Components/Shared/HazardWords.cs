using Codex.Localization;
using Codex.Plugin.Abstractions;
using Codex.Rules.Systems;
using Codex.Runtime;

namespace Codex.Web.Components.Shared;

/// <summary>The rows of a hazard entry in words, the same on its Library page and in the campaign book. <c>show</c> prepares a piece of the entry's own text for where it is shown.</summary>
public static class HazardWords
{
    /// <summary>What a way to find or disarm the hazard takes, without its name: "Dexterity DC 15; needs Thieves' tools; a failure sets it off".</summary>
    public static string Route(HazardRoute route, IReadOnlyList<HazardRoute> notice, SystemDefinition system, Localizer words, Func<string, string> show)
    {
        var parts = new List<string>();
        if (route.Action is { } action) parts.Add(show(action));
        // The check as the reader's language names it: the skill or attribute the stored key, label or canonical label stands for, else the words as written.
        if (route.Check is { } check)
        {
            var named = show(ActorChecks.Resolve(system, check)?.Label ?? check);
            parts.Add(route.Dc is { } dc ? words["Campaign.Book.Hazard.Check", named, dc] : named);
        }
        else if (route.Dc is { } bare) parts.Add(words["Campaign.Book.Hazard.Dc", bare]);
        if (route.Needs is { } needs) parts.Add(words["Campaign.Book.Hazard.Needs", show(needs)]);
        if (route.After is { } after) parts.Add(words["Campaign.Book.Hazard.After", show(notice.FirstOrDefault(r => r.Id == after)?.Shown ?? after)]);
        if (route.Successes > 1) parts.Add(words["Campaign.Book.Hazard.Successes", route.Successes]);
        if (route.TriggersOn.Any(w => string.Equals(w, "failure", StringComparison.OrdinalIgnoreCase))) parts.Add(words["Campaign.Book.Hazard.SetsOff"]);
        else if (route.TriggersOn.Any(w => string.Equals(w, HazardRoutes.CriticalFailure, StringComparison.OrdinalIgnoreCase))) parts.Add(words["Campaign.Book.Hazard.SetsOffCritical"]);
        if (route.Passive == false) parts.Add(words["Campaign.Book.Hazard.NoPassive"]);
        if (route.Rank is { } rank) parts.Add(words["Campaign.Book.Hazard.Rank", show(rank)]);
        if (route.Text is { } text) parts.Add(show(text));
        return string.Join("; ", parts);
    }

    /// <summary>"4d10 bludgeoning".</summary>
    public static string Damage(HazardDamagePart part, SystemDefinition system, Localizer words, Func<string, string> show)
    {
        var text = show(part.Type is { } kind ? part.Dice + " " + system.DisplayValue(kind) : part.Dice);
        return part.Count is { } count ? words["Campaign.Book.Hazard.Times", text, show(count)] : text;
    }

    /// <summary>"Poisoned (1 hour)".</summary>
    public static string Condition(HazardCondition condition, SystemDefinition system, Func<string, string> show) =>
        show(system.DisplayCondition(condition.Name)) + (condition.Lasts is { } lasts ? " (" + show(lasts) + ")" : string.Empty);
}
