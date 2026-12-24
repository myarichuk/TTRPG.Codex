using Codex.Localization;
using Codex.Plugin.Abstractions;
using Codex.Rules;

namespace Codex.Web.Components.Shared;

/// <summary>What the Use button of a feature that heals says (<see cref="FeatureCounter.Heals"/>), the same on the sheet and on the table's card.</summary>
internal static class HealingUse
{
    public static string Text(Localizer words, FeatureCounter counter, SystemDefinition? system) =>
        counter.HealsTemporary ? words["Actor.Features.UseTemporary", counter.Heals!, SystemDefinition.PrimaryShortNameOf(system)]
        : counter.HealsAtZero ? words["Actor.Features.UseAtZero", counter.Heals!, SystemDefinition.PrimaryShortNameOf(system)]
        : words["Actor.Features.UseHeals", counter.Heals!];

    /// <summary>The same with the feature's name first, for a screen reader.</summary>
    public static string Aria(Localizer words, FeatureCounter counter, string name, SystemDefinition? system) =>
        counter.HealsTemporary ? words["Actor.Features.UseTemporaryOther", name, counter.Heals!]
        : counter.HealsAtZero ? words["Actor.Features.UseAtZeroOther", name, counter.Heals!, SystemDefinition.PrimaryShortNameOf(system)]
        : words["Actor.Features.UseHealsOther", name, counter.Heals!];
}
