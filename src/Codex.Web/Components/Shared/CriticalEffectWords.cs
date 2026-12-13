using Codex.Localization;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Runtime;
using Codex.Web.Services;

namespace Codex.Web.Components.Shared;

/// <summary>A critical effect as one reader reads it: the group's word, the effect's text (empty when its entry could not be found), and what must be true for it to apply, all in the reader's language.</summary>
public sealed record ShownEffect(string Group, string Text, IReadOnlyList<string> Conditions);

/// <summary>The words around a critical effect (<c>Codex.Rules.CriticalEffect</c>): what must be true for it to apply, said the same way on an action's card and in a roll's result.</summary>
public static class CriticalEffectWords
{
    /// <summary>"Only when: Target is off-guard", or with several conditions (each a different way to have the effect) "Only when: A or B". The conditions are already in the reader's language.</summary>
    public static string When(Localizer l, IEnumerable<string> conditions) =>
        l["Actor.Actions.CritEffectWhen", string.Join($" {l["Actor.Actions.CritEffectOr"]} ", conditions)];

    /// <summary>
    /// A logged effect (canonical: the group, the rules entry's type and id, the system's own condition words) as <paramref name="culture"/>'s reader reads it, the way an outcome is worded per reader:
    /// the entry is looked up and read in the reader's translation of it, the words come from the system's translation. Without a system or a registry the words are the canonical ones and the text is empty.
    /// </summary>
    public static ShownEffect Show(RollLogEffect effect, SystemDefinition? definition, IContentRegistry? registry, string? culture)
    {
        var shown = definition?.Localize(culture);
        var word = shown?.DisplayValue(effect.Group) ?? effect.Group;
        var conditions = effect.Conditions.Select(c => shown?.DisplayValue(c) ?? c).ToList();
        var rule = definition != null && registry != null && effect.RuleType != null && effect.RuleId != null ? registry.GetEntry(definition.Id, effect.RuleType, effect.RuleId) : null;
        if (rule == null) return new ShownEffect(word, string.Empty, conditions);

        var canonical = new CriticalEffect(effect.Group, CriticalEffects.Line(rule, effect.Group) ?? string.Empty, effect.Conditions, rule);
        var (label, text) = CriticalEffects.Read(canonical, registry!.Show(rule, culture), word);
        return new ShownEffect(label, text, conditions);
    }
}
