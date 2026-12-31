using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Runtime;
using Codex.Web.Components.Shared;
using Codex.Web.Services;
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
    // Who the player wants the character to be: for the advice and the suggested history. Not stored.
    private string creationConcept = string.Empty;
    private int? pendingMark;

    private IReadOnlyList<LayoutSection> CreationSteps =>
        CanEdit && actor?.Kind == ActorKind.PlayerCharacter && evaluation != null ? CharacterCreation.StepsFor(system, editSheet) : Array.Empty<LayoutSection>();

    /// <summary>The kits the character's class and background print (<see cref="InventoryRules.Kits"/>), read off the entries as written, whatever the reader's language.</summary>
    private IReadOnlyList<StartingKit> KitsOnOffer(InventoryRules rules)
    {
        var kits = new List<StartingKit>();
        foreach (var from in rules.Kits)
        {
            if (system?.ActorFields.FirstOrDefault(f => f.Key == from.Field) is not { TargetEntityType: { } type } || editSheet.GetValueOrDefault(from.Field)?.ToString() is not { Length: > 0 } id
                || resolver?.Resolve(type, id) is not { } entry) continue;
            kits.AddRange(StartingKits.Read(entry, from.Property, rules.Types.SelectMany(t => inventoryOptions.GetValueOrDefault(t) ?? Array.Empty<ContentEntry>()), rules.Coins?.Fields));
        }

        return kits;
    }

    private bool Creating => creationStep != null && CreationSteps.Count > 0;

    private IReadOnlyList<CreationGuide.StepView> CreationViews =>
        CreationSteps.Select((step, index) =>
        {
            var left = CharacterCreation.Gaps(system!, step, editSheet, evaluation!).Select(SayGap)
                .Concat(Problems(v => StepOf(v) == index).Select(Describe)).ToList();
            return new CreationGuide.StepView(StepName(step), step.Icon, StepHint(step), left, left.Count == 0 && index < creationReached && !Untouched(step), Untouched(step));
        }).ToList();

    /// <summary>The guide as the advice reads it: what each step still asks for, and the places in it a mark can point at.</summary>
    private IReadOnlyList<GuideStep> CreationPlaces() =>
        CreationSteps.Zip(CreationViews, (step, view) => new GuideStep(view.Name, view.Hint, view.Left, step.Widgets.Where(Shows).SelectMany(PlacesOf).ToList()))
            .Append(new GuideStep(L["Actor.Guide.Review"], L["Actor.Guide.ReviewHint"], Array.Empty<string>(), Array.Empty<GuidePlace>())).ToList();

    private IEnumerable<GuidePlace> PlacesOf(LayoutWidget widget)
    {
        GuideOption Entry(ContentEntry entry) => new(entry.Id, ContentRegistry.Name(entry, L.Culture.Name));
        switch (widget.Widget.ToLowerInvariant())
        {
            case "entry" or "fields":
                foreach (var field in schema!.Fields.Where(f => f.Key == widget.Key || widget.Keys.Contains(f.Key)))
                {
                    var type = field.TargetEntityType is { } target ? system!.FindType(target) : null;
                    var picked = Is(widget, "entry") && type != null && YamlValues.GetString(editSheet, field.Key) is { Length: > 0 } id ? resolver?.Resolve(type.Type, id) : null;
                    yield return new GuidePlace(field.Key, field.Label, type == null ? Array.Empty<GuideOption>() : EntriesFor(field).Select(Entry).ToList(), type?.Type,
                        picked == null ? null : EntryCards.PlainText(ContentRegistry.Show(picked, L.Culture.Name), type, CurrentLevel));
                }

                break;
            case "picks":
                foreach (var list in CharacterCreation.ListsOf(system!, widget, evaluation!))
                {
                    yield return new GuidePlace(list.Key, list.Label, CharacterCreation.OptionsFor(system!, list, evaluation!, CurrentLevel).Select(Entry).ToList(), list.TargetEntityType);
                }

                break;
            case "choices":
                foreach (var choice in evaluation!.PendingChoices.Concat(evaluation.MadeChoices).Where(c => CharacterCreation.Asks(system!, editSheet, widget, c)))
                {
                    yield return new GuidePlace(choice.Key, BonusNames.Source(choice.Label), choice.Options.Select(o => new GuideOption(o.Key, choice.IsRow ? ChoiceOptionText(choice, o).Name : BonusNames.Source(o.Label))).ToList());
                }

                break;
            case "attributes":
                yield return new GuidePlace("attributes", L["Actor.Sheet.Attributes"], Array.Empty<GuideOption>());
                foreach (var attribute in system!.Attributes) yield return new GuidePlace(attribute.Key, attribute.Label, Array.Empty<GuideOption>());
                break;
            case "inventory":
                yield return new GuidePlace(Rules!.Inventory!.Key, Rules.Inventory.Label, Array.Empty<GuideOption>());
                break;
            case "skills":
                yield return new GuidePlace(CharacterCreation.SkillsKey, Rules!.Skills!.Label, evaluation!.Skills.Select(s => new GuideOption(s.Key, s.Label)).ToList());
                break;
            case "list" or "table" or "text":
                var name = sheetView?.Kind?.Lists.FirstOrDefault(l => l.Key == widget.Key)?.Label ?? sheetView?.Kind?.KeyedLists.FirstOrDefault(l => l.Key == widget.Key)?.Label ?? widget.Label ?? widget.Key!;
                yield return new GuidePlace(widget.Key!, CreationText(name), Array.Empty<GuideOption>(), sheetView?.ListType(widget.Key!));
                break;
            case "history":
                yield return new GuidePlace("history", L["Actor.Sheet.History"], Array.Empty<GuideOption>());
                break;
        }
    }

    /// <summary>Goes to what the advice points at, opening its step. It is only shown: nothing is picked.</summary>
    private void GoToMark(GuideMark mark)
    {
        if (creationStep != mark.Step) GoToCreationStep(mark.Step);
        // A mark of a whole step is its title, which takes the focus as the step opens.
        if (mark.Key == null) return;
        focusCreationStep = false;
        pendingMark = mark.Number;
    }

    private string CreationText(string text) => system?.DisplayValue(text) ?? text;

    /// <summary>A step's name: as the system lists it, or the app's own word for a step it worked out from the rules.</summary>
    private string StepName(LayoutSection step) => step.Label == null && !WrittenSteps ? step.Section switch
    {
        CharacterCreation.AttributesStep => L["Actor.Sheet.Attributes"],
        CharacterCreation.SkillsStep => Rules!.Skills!.Label,
        CharacterCreation.PicksStep => L["Actor.Sheet.Picks"],
        CharacterCreation.InventoryStep => L["Actor.Sheet.Inventory"],
        _ => L["Actor.Guide.Story"]
    } : CreationText(step.Label ?? step.Section);

    private string? StepHint(LayoutSection step) => step.Hint != null ? CreationText(step.Hint) : WrittenSteps || step.Label != null ? null : step.Section switch
    {
        CharacterCreation.AttributesStep => L["Actor.Guide.AttributesHint"],
        CharacterCreation.SkillsStep => L["Actor.Guide.SkillsHint"],
        CharacterCreation.PicksStep => L["Actor.Guide.PicksHint"],
        CharacterCreation.InventoryStep => L["Actor.Guide.InventoryHint"],
        _ => L["Actor.Guide.StoryHint"]
    };

    private bool WrittenSteps => CharacterCreation.Written(system!, editSheet).Count > 0;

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
            "skills" => target == CharacterCreation.SkillsKey,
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

    /// <summary>Opens the guide at the first step that still asks for something, or that is only words and has none of them yet.</summary>
    private void StartCreation()
    {
        if (CharacterCreation.Begin(system!, editSheet)) Reevaluate();
        var first = CreationSteps.ToList().FindIndex(s => CharacterCreation.Gaps(system!, s, editSheet, evaluation!).Count > 0 || Unwritten(s));
        creationReached = 0;
        GoToCreationStep(first < 0 ? CreationSteps.Count : first);
    }

    /// <summary>Whether a step is about something the player writes or sets and all of it is as it was: nothing is asked for there, but nobody did it either. A step with
    /// nothing in it for this character (a fighter's spells) is done once it was seen, but not before the class is there to say so.</summary>
    private bool Untouched(LayoutSection step)
    {
        var filled = step.Widgets.Select(Filled).Where(f => f != null).ToList();
        return filled.Count > 0 ? filled.All(f => f == false)
            : CreationSteps.TakeWhile(s => s.Section != step.Section).Any(s => CharacterCreation.Gaps(system!, s, editSheet, evaluation!).Any(g => g.Kind == CreationGapKind.Entry));
    }

    private bool? Filled(LayoutWidget widget) => widget.Widget.ToLowerInvariant() switch
    {
        "entry" => !string.IsNullOrEmpty(YamlValues.GetString(editSheet, widget.Key ?? "")) ? true : null,
        "text" or "list" or "table" => Holds(widget.Key!),
        "fields" when widget.Keys.Count > 0 => widget.Keys.Any(Holds),
        "history" => !string.IsNullOrWhiteSpace(editBiography),
        "inventory" => Holds(Rules!.Inventory!.Key),
        "attributes" => evaluation?.Attributes?.Boosts?.Sources.Any(s => s.Slots.Any(x => x.Picked != null)) == true
            || system!.Attributes.Any(a => (YamlValues.GetInt(editSheet, SheetRuleEngine.BasePrefix + a.Key) ?? YamlValues.GetInt(editSheet, a.Key) ?? a.Default) != a.Default),
        // A choice made or a skill trained is the player's doing; none to make says nothing.
        "choices" => evaluation!.MadeChoices.Any(c => CharacterCreation.Asks(system!, editSheet, widget, c)) ? true : null,
        "skills" => evaluation?.FirstLevelSkills is { Left: 0 } ? true : null,
        "picks" => CharacterCreation.ListsOf(system!, widget, evaluation!).Any(l => evaluation!.ListPicks.GetValueOrDefault(l.Key)?.Count > 0) ? true : null,
        _ => null
    };

    private bool Holds(string key) => editSheet.GetValueOrDefault(key) switch
    {
        null => false,
        string text => !string.IsNullOrWhiteSpace(text),
        System.Collections.ICollection items => items.Count > 0,
        _ => true
    };

    private bool Unwritten(LayoutSection step) =>
        step.Widgets.Where(w => Is(w, "text")).ToList() is { Count: > 0 } texts && texts.All(w => string.IsNullOrWhiteSpace(YamlValues.GetString(editSheet, w.Key!)));

    private void GoToCreationStep(int step)
    {
        creationStep = Math.Clamp(step, 0, CreationSteps.Count);
        creationReached = Math.Max(creationReached, creationStep.Value);
        focusCreationStep = true;
    }

    /// <summary>Back or Next: what the step before holds is stored as the guide goes on, so a phone that drops the page halfway loses one step and not eight. A step a strict campaign
    /// would refuse stays unsaved, as on the sheet, and is said at the end.</summary>
    private async Task GoAndKeepAsync(int step)
    {
        GoToCreationStep(step);
        if (saveGate.IsBusy || DirtyCount == 0 || (evaluation is { HasViolations: true } && Enforcement == "strict" && !access!.IsDm)) return;
        await (keeping = saveGate.RunAsync(async () =>
        {
            ApplyEdits(actor!);
            var kept = new Dictionary<string, object>(editSheet);
            if (!await TrySaveActorAsync()) return;
            loadedSheet = new Dictionary<string, object>(kept);
            baselineSheet = kept;
        }));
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
        DropOutgrownEntries(field);
        TakeOnlyOptions();
        return Task.CompletedTask;
    }

    /// <summary>An entry picked for the one just replaced (the old class's subclass) no longer fits: a card list has no "none" to go back to, so it is taken off, and the guide asks again.</summary>
    private void DropOutgrownEntries(string changed)
    {
        var outgrown = CreationSteps.SelectMany(s => s.Widgets).Where(w => Is(w, "entry") && w.Key != changed)
            .Where(w => YamlValues.GetString(editSheet, w.Key!) is { Length: > 0 } held && evaluation!.AllowedOptions.TryGetValue(w.Key!, out var allowed) && allowed.All(e => e.Id != held)).ToList();
        foreach (var widget in outgrown) editSheet.Remove(widget.Key!);
        if (outgrown.Count > 0) Reevaluate();
    }

    /// <summary>A field of the open step the rules leave exactly one entry for (the feat a background grants) takes it: there is nothing to choose.</summary>
    private void TakeOnlyOptions()
    {
        if (creationStep is not { } at || at >= CreationSteps.Count || evaluation == null) return;
        var taken = false;
        foreach (var key in CreationSteps[at].Widgets.Where(w => Is(w, "fields")).SelectMany(w => w.Keys))
        {
            if (evaluation.AllowedOptions.GetValueOrDefault(key) is not { Count: 1 } only || YamlValues.GetString(editSheet, key) == only[0].Id
                || gmWords?.Refuses(only[0].Type, only[0].Id) == true) continue;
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
