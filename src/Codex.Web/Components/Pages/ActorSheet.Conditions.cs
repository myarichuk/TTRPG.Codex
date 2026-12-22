using Codex.Rules;
using Codex.Runtime;
using Codex.Web.Components.Shared;
using Codex.Web.Services;

namespace Codex.Web.Components.Pages;

/// <summary>Conditions and spell effects, and the live view of the sheet they are worked out on (docs/SHEET_CONDITIONS_DESIGN.md).</summary>
public partial class ActorSheet
{
    /// <summary>The live table, when this actor is at it: a session is on and the actor is in play.</summary>
    private CampaignRuntime? TableOfActor() =>
        actor != null && RuntimeManager.TryGet(CampaignId) is { ActiveSession: not null } live && live.HasActor(actor.Id) ? live : null;

    // The stored sheet and the live view (docs/SHEET_CONDITIONS_DESIGN.md, "Storage"): editSheet is the stored sheet, the only thing the page edits and
    // saves. The live view is a copy for working numbers out while the actor is at a live table: the table's statuses and values over editSheet
    // (SheetConditions.LiveView). It is never assigned to editSheet, never edited and never saved, so a status the table holds is not written into the sheet.

    /// <summary>A copy of the sheet as the table has it, for evaluating; null off the table (the sheet alone counts then). Read from the runtime's snapshot, not its loop-owned state.</summary>
    private Dictionary<string, object>? LiveView() =>
        system != null && actor != null && TableOfActor() is { } live && live.Snapshot.Actor(actor.Id) is { } state
            ? state.LiveView(system, editSheet)
            : null;

    /// <summary>What rolls and bonuses are worked out on: the live view at a live table, else the sheet being edited. Read only.</summary>
    private Dictionary<string, object> RulesSheet() => LiveView() ?? editSheet;

    // ---- Conditions and spell effects (docs/SHEET_CONDITIONS_DESIGN.md, "Sheet and table") ----

    /// <summary>The conditions and effects that hold, with their values: the table's while the actor is at a live table, else the sheet's own. Then the ones a track
    /// brings (a wound state), which say which track and have no remove button: they end when the number changes.</summary>
    private IReadOnlyList<ConditionLine> HeldConditions
    {
        get
        {
            if (system == null) return Array.Empty<ConditionLine>();
            var held = ConditionLines.Holding(system, RulesSheet(), StatusReasons());
            var brought = evaluation?.Model?.TrackConditions.Where(t => !held.Any(l => string.Equals(l.Name, t.Key, StringComparison.OrdinalIgnoreCase)))
                .Select(t => new ConditionLine(t.Key, null, new[] { system.DisplayValue(t.Value) }, Listed: false)).ToList();
            return brought is { Count: > 0 } ? held.Concat(brought).ToList() : held;
        }
    }

    /// <summary>The reasons the table's statuses were set for, by name (they are on the effects, not the sheet); empty off the table.</summary>
    private IReadOnlyDictionary<string, string>? StatusReasons() =>
        actor != null && TableOfActor() is { } live && live.Snapshot.Actor(actor.Id) is { } state
            ? state.Effects.Where(e => !string.IsNullOrEmpty(e.Reason)).GroupBy(e => e.EffectId, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First().Reason!, StringComparer.OrdinalIgnoreCase)
            : null;

    /// <summary>The endings of the table's statuses by name (rounds left, the moment one waits for): a chip reads them before it says "until removed". Null off the table.</summary>
    private IReadOnlyDictionary<string, LiveEnding>? StatusEndings() =>
        actor != null && TableOfActor() is { } live && live.Snapshot.Actor(actor.Id) is { } state
            ? state.Effects.GroupBy(e => e.EffectId, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => LiveEnding.From(LiveEnding.Best(g)), StringComparer.OrdinalIgnoreCase)
            : null;

    /// <summary>Only the GM sets conditions on the sheet, and only off the table: at a live table they belong to the table (its statuses and values), and
    /// a save would be merged over them.</summary>
    private bool CanSetConditions => access?.IsDm == true && actor != null && TableOfActor() == null;

    /// <summary>Each valued condition's value on the sheet being edited, by key.</summary>
    private IReadOnlyDictionary<string, int> SheetConditionValues() =>
        ConditionLines.Valued(system, editSheet).ToDictionary(v => v.Key, v => (int)(YamlValues.ToNumber(editSheet.GetValueOrDefault(v.Key)) ?? 0));

    private void AdjustSheetCondition(string condition, int delta, string? reason = null)
    {
        if (!CanSetConditions || ConditionLines.ValuedNamed(system, editSheet, condition) is not { } valued) return;
        var now = (int)(YamlValues.ToNumber(editSheet.GetValueOrDefault(valued.Key)) ?? 0);
        var next = Math.Clamp(now + delta, 0, valued.Max ?? int.MaxValue);
        editSheet[valued.Key] = (long)next;
        // The reason belongs to the condition from the level that started it until it ends: set when it rises from 0 (none given clears an old one), gone at 0.
        if (next <= 0) SheetConditions.ClearReason(editSheet, valued.Name);
        else if (now <= 0) SheetConditions.SetReason(editSheet, valued.Name, reason);
        Reevaluate();
    }

    private void AddSheetCondition(string typed, string typedReason)
    {
        var name = ConditionLines.Canonical(system, typed);
        var reason = SheetConditions.CleanReason(typedReason);
        if (!CanSetConditions || name.Length == 0) return;
        if (ConditionLines.ValuedNamed(system, editSheet, name) is { } valued)
        {
            // A valued condition is its value, never a listed name: adding it starts it at 1.
            if ((YamlValues.ToNumber(editSheet.GetValueOrDefault(valued.Key)) ?? 0) <= 0) AdjustSheetCondition(valued.Name, 1, reason);
            return;
        }

        var raw = SheetRuleEngine.RawList(editSheet, SheetModel.ConditionsKey);
        if (raw.Contains(name, StringComparer.OrdinalIgnoreCase)) return;
        SheetConditions.SetReason(editSheet, name, reason);
        SetRawList(SheetModel.ConditionsKey, raw.Append(name).ToList());
        // A sheet's list keeps no ending, so a count of rounds cannot run here (docs/CAMPAIGN_CONDITIONS_DESIGN.md, 4.7). A moment default still holds: it ends at the creature's next such rest at the table.
        if (ConditionWords.CampaignNamed(system, name) is { Ends.Rounds: > 0 }) flash = Flash.Info(L["Combat.OnSheet.RoundsDefault"]);
    }

    /// <summary>Only the GM waives a derived condition, at a live table or off it.</summary>
    private bool CanWaiveConditions => access?.IsDm == true && actor != null && system?.SheetRules != null;

    /// <summary>Sets aside a condition the sheet works out by itself, with a reason. At a live table the table's command does it (logged, undoable, GM only); off the table the sheet being
    /// edited takes the waive and Save writes it, as it writes every other edit.</summary>
    private async Task WaiveSheetConditionAsync(string condition, string? reason)
    {
        if (!CanWaiveConditions || actor == null) return;
        if (TableOfActor() is { } live)
        {
            var (done, problem) = await live.TrySendAsync(new WaiveConditionCommand(actor.Id, condition, reason, access!.UserId, AsGm: true), L, Logger);
            if (problem != null) flash = problem;
            if (!done) return;
            SyncWaivesFromTable(live);
            Reevaluate();
            return;
        }

        if (system != null && SheetConditions.Derivable(system).Contains(condition, StringComparer.OrdinalIgnoreCase) && SheetConditions.SetWaived(editSheet, condition, reason)) Reevaluate();
    }

    private async Task LiftSheetWaiveAsync(string condition)
    {
        if (!CanWaiveConditions || actor == null) return;
        if (TableOfActor() is { } live)
        {
            var (done, problem) = await live.TrySendAsync(new LiftWaiveCommand(actor.Id, condition, access!.UserId, AsGm: true), L, Logger);
            if (problem != null) flash = problem;
            if (!done) return;
            SyncWaivesFromTable(live);
            Reevaluate();
            return;
        }

        if (SheetConditions.LiftWaived(editSheet, condition)) Reevaluate();
    }

    /// <summary>The table's command already wrote the waives to its copy of the sheet. The page takes them over in what it edits, what it loaded and its save baseline alike, so the
    /// next Save sees nothing changed there: the save would otherwise put a lifted waive back (or drop a new one) as the page's own edit.</summary>
    private void SyncWaivesFromTable(CampaignRuntime live)
    {
        if (actor == null) return;
        var waived = live.Snapshot.Actor(actor.Id)?.SheetWaived;
        foreach (var sheet in new[] { editSheet, loadedSheet, baselineSheet })
        {
            if (waived == null || waived.Count == 0) sheet.Remove(SheetModel.WaivedConditionsKey);
            else sheet[SheetModel.WaivedConditionsKey] = waived.ToDictionary(p => p.Key, p => (object)p.Value);
        }
    }

    private void RemoveSheetCondition(string name)
    {
        if (!CanSetConditions) return;
        SheetConditions.ClearReason(editSheet, name);
        var kept = SheetRuleEngine.RawList(editSheet, SheetModel.ConditionsKey).Where(c => !string.Equals(c, name, StringComparison.OrdinalIgnoreCase)).ToList();
        // What the condition leaves behind when it ends (Prone after Unconscious) stays listed.
        if (system != null) kept.AddRange(SheetConditions.Stays(system, name).Where(s => !kept.Contains(s, StringComparer.OrdinalIgnoreCase)));
        SetRawList(SheetModel.ConditionsKey, kept);
    }
}
