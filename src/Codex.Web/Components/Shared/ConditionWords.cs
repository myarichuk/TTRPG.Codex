using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Codex.Localization;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Components;
using Codex.Runtime;

namespace Codex.Web.Components.Shared;

/// <summary>What a status says about how long it lasts, as the pages read it from <see cref="EffectSnapshot"/>: the rounds left (negative: none counted) and the moment it
/// waits for. A status with an <see cref="EndsAt"/> is indefinite in rounds, so a page must read this before it says "until removed".</summary>
public sealed record LiveEnding(int RoundsRemaining, EffectExpiry Expiry, EffectEnd? EndsAt)
{
    public bool IsIndefinite => RoundsRemaining < 0;

    public static LiveEnding From(EffectSnapshot effect) => new(effect.RoundsRemaining, effect.Expiry, effect.EndsAt);

    /// <summary>Of several statuses of one name, the one a chip should tell: one with a moment it waits for first, then the most rounds left (a status with no count last).</summary>
    public static EffectSnapshot Best(IEnumerable<EffectSnapshot> same) =>
        same.OrderByDescending(e => e.EndsAt != null).ThenByDescending(e => e.RoundsRemaining).First();
}

/// <summary>A campaign condition in words, for its chip's card: what the GM wrote (<see cref="Description"/>, markdown), what it does (<see cref="Effects"/>) and how it ends
/// (<see cref="Ending"/>).</summary>
public sealed record ConditionWordLines(string? Description, IReadOnlyList<string> Effects, string Ending);

/// <summary>
/// A campaign condition in words (docs/CAMPAIGN_CONDITIONS_DESIGN.md, 7.2): "Checks −2 (status)", "Speed −10", "Brings Fascinated", and "2 rounds left",
/// "Until Ash's next Long Rest", "Until removed", "Steps down by 1 at Daily preparations". Written from the localized merged definition (target labels, the system's
/// words for its rests and moments) and the reader's language, as plain data, so each is tested without a page. A creature's name is the one the viewer is shown, wrapped in
/// Unicode isolates so it reads right in a sentence of the other direction.
/// </summary>
public static class ConditionWords
{
    private static readonly ConditionalWeakTable<SystemDefinition, ConditionVocabulary> Vocabularies = new();
    private static readonly Regex ValueForm = new(@"^(-)?\s*(?:(\d+(?:\.\d+)?)\s*\*\s*)?value$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>The vocabulary of <paramref name="system"/>, worked out once for each definition (it is not cheap, and a chip reads it on every render).</summary>
    public static ConditionVocabulary VocabularyOf(SystemDefinition system) => Vocabularies.GetValue(system, ConditionVocabulary.For);

    /// <summary>A name in Unicode isolates: a Latin name in a Hebrew sentence (or the other way round) keeps its place.</summary>
    public static string Isolate(string text) => "⁨" + text + "⁩";

    /// <summary>The campaign's own condition of this name (without regard to case), or null.</summary>
    public static CampaignConditionDefinition? CampaignNamed(SystemDefinition? system, string name) =>
        system?.FindCampaignCondition(name);

    /// <summary>Whether <paramref name="name"/> is one of the campaign's own conditions.</summary>
    public static bool IsCampaign(SystemDefinition? system, string name) => CampaignNamed(system, name) != null;

    /// <summary>The moments a status may be told to last until: each rest and moment of the table (<see cref="ConditionVocabulary.EndMoments"/>), in the system's order.</summary>
    public static IReadOnlyList<GrantName> EndMoments(SystemDefinition system) => VocabularyOf(system).EndMoments;

    /// <summary>A rest or a moment as the table reads it: a rest by its name in the reader's language, another moment by the system's label, as the log's lines do.</summary>
    public static string MomentLabel(Localizer L, SystemDefinition? system, string moment) =>
        SystemMoments.Find(system, moment) is { } found
            ? found.Kind switch
            {
                MomentKind.Rest => system!.DisplayValue(found.Key),
                MomentKind.Dawn => L["Combat.Dawn"],   // the built-in moment's label is its key: say it in the reader's language
                _ => found.Label
            }
            : moment;

    /// <summary>The same label in Unicode isolates, for a sentence: a Latin moment name in a Hebrew line (or the other way round) keeps its place.</summary>
    public static string MomentIsolated(Localizer L, SystemDefinition? system, string moment) => Isolate(MomentLabel(L, system, moment));

    /// <summary>The lines of a campaign condition's card, or null for a name that is not one. <paramref name="value"/> is the level of a valued condition as held (the effects then
    /// say the amount at that level); <paramref name="live"/> is the status's ending when it is one (null for a name on a sheet's list, or a card away from any creature);
    /// <paramref name="creature"/> is the name the viewer is shown for the creature; <paramref name="onSheetList"/> says the name is on a sheet's list, where a count of rounds
    /// cannot be kept (4.7).</summary>
    public static ConditionWordLines? Lines(Localizer L, SystemDefinition? system, string name, int? value = null, LiveEnding? live = null, string creature = "", bool onSheetList = false)
    {
        if (system == null || CampaignNamed(system, name) is not { } campaign) return null;
        var effect = SheetConditions.EffectOf(system, name)?.Effect;
        return new ConditionWordLines(campaign.Description, Effects(L, system, effect, value), Ending(L, system, name, live, creature, onSheetList));
    }

    /// <summary>The damage a status deals at the end of each turn, as its chip says it: "2d6 fire", in the reader's words; null when it deals none.</summary>
    public static string? DamageOf(Localizer L, SystemDefinition? system, EffectDamage? damage) =>
        damage == null ? null : $"{Bidi.Ltr(damage.Dice, L.Culture)} {(damage.Type == null ? null : system?.DisplayValue(damage.Type) ?? damage.Type)}".Trim();

    /// <summary>What a condition's effect does, one line each: each modifier (a tick box that counts only when ticked is left out), a valued condition's highest value, and what it brings.</summary>
    public static IReadOnlyList<string> Effects(Localizer L, SystemDefinition system, ConditionEffectDefinition? effect, int? value = null)
    {
        var lines = new List<string>();
        if (effect == null) return lines;
        var targets = VocabularyOf(system).Targets;
        foreach (var modifier in effect.Modifiers.Where(m => m.OptIn == null))
        {
            var label = targets.FirstOrDefault(t => string.Equals(t.Key, modifier.Target, StringComparison.OrdinalIgnoreCase))?.Label ?? modifier.Target;
            var amount = Bidi.Ltr(Amount(modifier.Amount, value, out var perValue), L.Culture);
            var text = L[perValue ? "Combat.Words.PerValue" : "Combat.Words.Modifier", label, amount];
            lines.Add(string.IsNullOrWhiteSpace(modifier.Type) || string.Equals(modifier.Type, "untyped", StringComparison.OrdinalIgnoreCase) ? text : $"{text} ({modifier.Type})");
        }

        if (effect.Value?.Max is { } max && int.TryParse(max, NumberStyles.Integer, CultureInfo.InvariantCulture, out var top)) lines.Add(L["Combat.Words.ValueMax", Bidi.Ltr(top.ToString(CultureInfo.InvariantCulture), L.Culture)]);
        if (effect.Implies.Count > 0) lines.Add(L["Combat.Words.Brings", string.Join(", ", effect.Implies.Select(i => system.DisplayCondition(i.Condition)))]);
        return lines;
    }

    /// <summary>How the condition ends, in a sentence. A valued condition steps down by its <c>decrease</c> (or lasts until lowered). A status counts what it holds: the moment it waits for
    /// first (<see cref="LiveEnding.EndsAt"/>), else its rounds left, else nothing (until removed). With no status the entry's default is told: a moment, or rounds (not on a
    /// sheet's list, which keeps no count of them), or until removed.</summary>
    public static string Ending(Localizer L, SystemDefinition? system, string name, LiveEnding? live, string creature, bool onSheetList = false) =>
        EndingOf(L, system, system == null ? null : SheetConditions.EffectOf(system, name)?.Effect, CampaignNamed(system, name), live, creature, onSheetList);

    /// <summary>The words of a campaign condition that is not (yet) in a definition: a draft in the homebrew form, or an entry the merge left out. Its effects and its ending as
    /// the entry writes them (<see cref="CampaignConditions.Read"/>), with no creature: a moment reads "Until the creature's next Long Rest". A modifier with no target or no
    /// amount, and an implied condition with no name, are rows still being filled in and are left out.</summary>
    public static ConditionWordLines Preview(Localizer L, SystemDefinition? system, ContentEntry entry)
    {
        var read = CampaignConditions.Read(entry);
        var effect = new ConditionEffectDefinition
        {
            Modifiers = read.Effect.Modifiers.Where(m => m.Target.Length > 0 && m.Amount.Trim().Length > 0).ToList(),
            Value = read.Effect.Value,
            Implies = read.Effect.Implies.Where(i => i.Condition.Length > 0).ToList()
        };
        return new ConditionWordLines(read.Definition.Description, system == null ? Array.Empty<string>() : Effects(L, system, effect), EndingOf(L, system, effect, read.Definition, null, string.Empty));
    }

    /// <summary><see cref="Ending"/> for an effect and a definition the caller already holds.</summary>
    public static string EndingOf(Localizer L, SystemDefinition? system, ConditionEffectDefinition? effect, CampaignConditionDefinition? campaign, LiveEnding? live, string creature, bool onSheetList = false)
    {
        if (effect?.Value is { } valued)
        {
            if (valued.Decrease is not { } decrease) return L["Combat.Lasts.UntilRemoved"];
            var by = Bidi.Ltr(decrease.By.ToString(CultureInfo.InvariantCulture), L.Culture);
            return decrease.On.ToLowerInvariant() switch
            {
                "turnend" => L["Combat.Words.StepsDownEnd", by],
                "turnstart" => L["Combat.Words.StepsDownStart", by],
                _ => L["Combat.Words.StepsDown", by, MomentIsolated(L, system, decrease.On)]
            };
        }

        if (live?.EndsAt is { } end) return Moment(L, system, creature, end.Moment, end.Times);
        if (live != null) return live.IsIndefinite ? L["Combat.Lasts.UntilRemoved"] : L["Combat.Words.RoundsLeft", live.RoundsRemaining];

        if (campaign?.Ends is { } ends)
        {
            if (!string.IsNullOrWhiteSpace(ends.Moment)) return Moment(L, system, creature, ends.Moment, ends.Times ?? 1);
            if (!onSheetList && ends.Rounds is > 0 and var rounds) return L[string.Equals(ends.Turn, "start", StringComparison.OrdinalIgnoreCase) ? "Combat.EffectEndsStart" : "Combat.EffectEndsEnd", rounds];
        }

        return L["Combat.Lasts.UntilRemoved"];
    }

    /// <summary>What a chip says of a name that is only on the sheet's own list: "Set on the character sheet. Until removed.", except for a campaign condition whose default is a moment, which
    /// still ends there at the table (4.7) and says so.</summary>
    public static string SetOnSheetNote(Localizer L, SystemDefinition? system, string name, string creature) =>
        CampaignNamed(system, name)?.Ends is { Moment: { Length: > 0 } } ? L["Combat.SetOnSheetEnding", Ending(L, system, name, null, creature, onSheetList: true)] : L["Combat.SetOnSheet"];

    /// <summary>"It lasts until Ash's next Long Rest.": the same words the log writes when the status is added (<c>Status.UntilMoment</c>, and <c>Status.UntilMomentTimes</c> above one time).</summary>
    public static string Moment(Localizer L, SystemDefinition? system, string creature, string moment, int times)
    {
        var label = MomentIsolated(L, system, moment);
        // No creature (the form's preview, the Library's card): "the creature's", in words of its own.
        if (creature.Length == 0) return times > 1 ? L["Wizard.Condition.Words.UntilMomentTimes", label, times] : L["Wizard.Condition.Words.UntilMoment", label];
        var who = Isolate(creature);
        return times > 1 ? L["Event.Status.UntilMomentTimes", who, label, times] : L["Event.Status.UntilMoment", who, label];
    }

    /// <summary>An amount as a signed number ("−2", "+1"), or the formula as written. A <c>value</c> or <c>-value</c> amount reads as the number it makes at <paramref name="value"/>,
    /// or as one step of the value (<paramref name="perValue"/>) when none is given.</summary>
    private static string Amount(string raw, int? value, out bool perValue)
    {
        perValue = false;
        var text = raw.Trim();
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)) return Signed(number);
        if (ValueForm.Match(text) is { Success: true } form)
        {
            var step = (form.Groups[1].Success ? -1 : 1) * (form.Groups[2].Success ? double.Parse(form.Groups[2].Value, CultureInfo.InvariantCulture) : 1);
            if (value is { } level) return Signed(step * level);
            perValue = true;
            return Signed(step);
        }

        return text;
    }

    private static string Signed(double number) => (number < 0 ? "−" : "+") + Math.Abs(number).ToString(CultureInfo.InvariantCulture);
}
