using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Runtime;
using Codex.Web.Components.Shared;
using Microsoft.JSInterop;

namespace Codex.Web.Components.Pages;

/// <summary>The guided creation: the sheet's own widgets, shown a step at a time as the system's <c>creation</c> lists them.</summary>
public partial class ActorSheet
{
    /// <summary>The address fragment that opens a sheet in its guided creation.</summary>
    public const string CreationFragment = "create";

    // The open step of the guide; null shows the sheet. The number of steps is the review.
    private int? creationStep;
    // The furthest step reached: a step with nothing to ask for is only done once it was seen.
    private int creationReached;
    private bool creationFragmentRead;
    private bool focusCreationStep;

    private IReadOnlyList<LayoutSection> CreationSteps =>
        CanEdit && actor?.Kind == ActorKind.PlayerCharacter && evaluation != null ? CharacterCreation.StepsFor(system, editSheet) : Array.Empty<LayoutSection>();

    private bool Creating => creationStep != null && CreationSteps.Count > 0;

    private IReadOnlyList<CreationGuide.StepView> CreationViews =>
        CreationSteps.Select((step, index) =>
        {
            var left = CharacterCreation.Gaps(system!, step, editSheet, evaluation!).Select(SayGap)
                .Concat(Problems(v => StepOf(v) == index).Select(Describe)).ToList();
            return new CreationGuide.StepView(CreationText(step.Label ?? step.Section), step.Icon, step.Hint == null ? null : CreationText(step.Hint), left, left.Count == 0 && index < creationReached);
        }).ToList();

    private string CreationText(string text) => system?.DisplayValue(text) ?? text;

    private string SayGap(CreationGap gap) => gap.Kind switch
    {
        CreationGapKind.Entry => L["Actor.Guide.GapEntry", gap.Label],
        CreationGapKind.Points => L["Actor.Guide.GapPoints", gap.Count],
        CreationGapKind.Bonuses => L["Actor.Guide.GapBonuses", gap.Label],
        _ => L["Actor.Guide.GapMore", BonusNames.Source(gap.Label), gap.Count]
    };

    /// <summary>The step a problem is fixed in: the one that holds its field, list or choice; -1 when none does (it stays in the plate's list).</summary>
    private int StepOf(RuleViolation violation)
    {
        var target = RuleTarget(violation);
        var choice = evaluation?.PendingChoices.Concat(evaluation.MadeChoices).FirstOrDefault(c => c.Key == violation.FieldKey);
        return CreationSteps.ToList().FindIndex(s => s.Widgets.Any(w => w.Widget.ToLowerInvariant() switch
        {
            "attributes" => target is "attributes" or "increases" or "boosts" || target.StartsWith(SheetRuleEngine.BoostKeyPrefix, StringComparison.Ordinal) || attributeKeys.Contains(target),
            "inventory" => target == Rules?.Inventory?.Key,
            "choices" => choice != null && CharacterCreation.Asks(system!, editSheet, w, choice),
            _ => w.Key == target || w.Keys.Contains(target)
        }));
    }

    /// <summary>How much a new character's guide would still ask for; 0 on a sheet past its first level, which the guide is not for.</summary>
    private int CreationLeft => CurrentLevel > 1 ? 0 : CreationSteps.Sum(s => CharacterCreation.Gaps(system!, s, editSheet, evaluation!).Count);

    private void OpenCreationFromAddress()
    {
        if (creationFragmentRead || evaluation == null) return;
        creationFragmentRead = true;
        if (Nav.ToAbsoluteUri(Nav.Uri).Fragment.TrimStart('#') != CreationFragment || CreationSteps.Count == 0) return;
        StartCreation();
        StateHasChanged();
    }

    /// <summary>Opens the guide at the first step that still asks for something.</summary>
    private void StartCreation()
    {
        var first = CreationSteps.ToList().FindIndex(s => CharacterCreation.Gaps(system!, s, editSheet, evaluation!).Count > 0);
        creationReached = 0;
        GoToCreationStep(first < 0 ? CreationSteps.Count : first);
    }

    private void GoToCreationStep(int step)
    {
        creationStep = Math.Clamp(step, 0, CreationSteps.Count);
        creationReached = Math.Max(creationReached, creationStep.Value);
        focusCreationStep = true;
    }

    /// <summary>In the guide, the way to a problem is the step that fixes it. One no step fixes is on the sheet, so the guide gives way to it.</summary>
    private async Task<bool> ShowInCreationAsync(RuleViolation problem)
    {
        if (!Creating) return false;
        if (StepOf(problem) is var step && step < 0)
        {
            await LeaveCreationAsync();
            return false;
        }

        GoToCreationStep(step);
        if (IsChoice(problem.FieldKey)) return true;
        focusCreationStep = false;
        pendingRule = RuleTarget(problem);
        return true;
    }

    private async Task LeaveCreationAsync()
    {
        creationStep = null;
        // A reload opens the sheet, not the guide again.
        await JS.InvokeVoidAsync("codex.replaceUrl", Nav.ToAbsoluteUri(Nav.Uri).GetLeftPart(UriPartial.Query));
    }

    private async Task FinishCreationAsync()
    {
        await SaveAsync();
        // Refused (a strict rule is broken, or someone saved meanwhile): the guide stays, with the reason above it.
        if (DirtyCount == 0) await LeaveCreationAsync();
    }

    private Task PickEntryAsync(string field, string entryId)
    {
        editSheet[field] = entryId;
        Reevaluate();
        TakeOnlyOptions();
        return Task.CompletedTask;
    }

    /// <summary>A field of the open step the rules leave exactly one entry for (the feat a background grants) takes it: there is nothing to choose.</summary>
    private void TakeOnlyOptions()
    {
        if (creationStep is not { } at || at >= CreationSteps.Count || evaluation == null) return;
        var taken = false;
        foreach (var key in CreationSteps[at].Widgets.Where(w => Is(w, "fields")).SelectMany(w => w.Keys))
        {
            if (evaluation.AllowedOptions.GetValueOrDefault(key) is not { Count: 1 } only || YamlValues.GetString(editSheet, key) == only[0].Id) continue;
            editSheet[key] = only[0].Id;
            taken = true;
        }

        if (taken) Reevaluate();
    }

    /// <summary>What a reference field may hold now: what the rules leave of it, else every entry on offer to this campaign.</summary>
    private IReadOnlyList<ContentEntry> EntriesFor(FieldDefinition field)
    {
        var ids = fieldOptions.GetValueOrDefault(field.Key) ?? referenceOptions.GetValueOrDefault(field.TargetEntityType ?? "") ?? Array.Empty<(string Id, string Name)>();
        return ids.Select(o => resolver?.Resolve(field.TargetEntityType!, o.Id)).OfType<ContentEntry>().ToList();
    }
}
