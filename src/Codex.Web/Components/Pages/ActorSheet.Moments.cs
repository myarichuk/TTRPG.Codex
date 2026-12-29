using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Runtime;
using Codex.Web.Components.Shared;
using Codex.Web.Services;

namespace Codex.Web.Components.Pages;

/// <summary>Moments and rests: what they refill, the choices they reopen, and the slots and counters spent between them.</summary>
public partial class ActorSheet
{
    // What each declared moment's onSet value held when last looked at, so a change of it is seen as the value being set.
    private readonly Dictionary<string, string?> onSetSeen = new(StringComparer.Ordinal);

    private string? OnSetValue(string key) => editSheet.TryGetValue(key, out var raw) ? Convert.ToString(raw, System.Globalization.CultureInfo.InvariantCulture) : null;

    /// <summary>Remembers the values the declared moments watch (when the sheet loads), so only a later change of one fires its moment.</summary>
    private void SeeOnSetValues()
    {
        onSetSeen.Clear();
        foreach (var moment in SystemMoments.Of(system).Where(m => m.OnSet != null)) onSetSeen[moment.OnSet!] = OnSetValue(moment.OnSet!);
    }

    /// <summary>The declared moments whose <c>onSet</c> value changed since it was last seen.</summary>
    private List<string> MomentsSetByEdit()
    {
        var fired = new List<string>();
        if (!CanEdit) return fired;
        foreach (var moment in SystemMoments.Of(system).Where(m => m.Kind == MomentKind.Declared && m.OnSet != null))
        {
            var now = OnSetValue(moment.OnSet!);
            if (onSetSeen.TryGetValue(moment.OnSet!, out var was) && was == now) continue;
            onSetSeen[moment.OnSet!] = now;
            fired.Add(moment.Key);
        }

        return fired;
    }

    /// <summary>A moment (or rest) fired on the sheet: where the table runs it, the table's own command does (so the refill is logged, undoable
    /// and not lost to the merge on save); otherwise it is applied to the sheet being edited, to be saved with it.</summary>
    private async Task FireMomentAsync(string moment)
    {
        if (system == null || actor == null || !CanEdit) return;
        if (TableOfActor() is { } live)
        {
            await RunAtTableAsync(live, new MomentCommand(actor.Id, moment), moment);
            return;
        }

        flash = null;
        var before = new Dictionary<string, object>(editSheet);
        RefillFeatureCounters(moment);
        // The slot pools that recover at this moment fill up, as the table's moment command does.
        SystemMoments.RefillSlots(system, editSheet, moment);

        await RaiseOnSheetAsync(moment, new Dictionary<string, object?>(StringComparer.Ordinal));

        RunScripts(AbilityScripts.OnMoment, new Dictionary<string, object?> { ["name"] = SystemMoments.Find(system, moment)?.Key ?? moment });

        // Off the table the sheet page lowers the conditions that fall at this moment itself, as the table does after the event (frightened 2 -> 1).
        if (flash == null && SheetConditions.IsDropMoment(system, moment)) SheetConditions.Drop(system, editSheet, moment);
        OfferChoicesAfter(moment);
        if (flash == null) SayMoment(moment, before);
        SayScripts();
        Reevaluate();
    }

    // What ability scripts said since the last message, for the one that follows.
    private readonly List<AbilityScriptNote> scriptNotes = new();

    /// <summary>Tells the sheet's abilities that something happened, away from the table: what their scripts ask is written to the sheet being edited.</summary>
    private void RunScripts(string function, Dictionary<string, object?> fields, AbilityRef? only = null)
    {
        if (system == null || resolver == null) return;
        var host = new SheetScriptHost(system, resolver, editSheet, actor?.Kind == ActorKind.PlayerCharacter, linkedSheets);
        AbilityScripts.Raise(system, resolver, function, fields, host, only);
        scriptNotes.AddRange(host.Notes);
    }

    /// <summary>Adds what the scripts said to the status message; a script that failed makes it an error.</summary>
    private void SayScripts()
    {
        if (scriptNotes.Count == 0) return;
        var said = scriptNotes.Select(n => L["Actor.Script." + n.Kind, BonusNames.Source(n.Ability), n.Text].ToString()).ToList();
        var failed = scriptNotes.Any(n => n.Kind is AbilityScriptNoteKind.Failed or AbilityScriptNoteKind.Skipped);
        scriptNotes.Clear();
        if (flash != null) said.Insert(0, flash.Text);
        flash = failed || flash?.Tone == FlashTone.Error ? Flash.Error(string.Join(" ", said)) : Flash.Info(string.Join(" ", said));
    }

    /// <summary>A use of an ability whose script hears it: spent and run by the table's own command where there is a table, otherwise on the sheet being edited. False when what it
    /// costs is not there.</summary>
    private async Task<bool> UseAbilityAsync(AbilityUse use)
    {
        if (actor == null || !CanEdit) return false;
        flash = null;
        if (TableOfActor() is { } live)
        {
            var spend = use.Cost is { } price ? new AdjustResourceCommand(actor.Id, price.Key, price.Delta, price.Label) { UseOf = use.Ability } : null;
            var (done, problem) = await SendFromSheetAsync(live, spend ?? (IRuntimeCommand)new UseAbilityCommand(actor.Id, use.Ability));
            if (problem != null) flash = problem;
            StateHasChanged();
            return done && spend?.Succeeded != false;
        }

        if (use.Cost is { } cost && !await SpendOnSheet(cost)) return false;
        RunScripts(AbilityScripts.OnUsed, new Dictionary<string, object?>(), use.Ability);
        SayScripts();
        Reevaluate();
        StateHasChanged();
        return true;
    }

    /// <summary>The system's own handler for a moment or a rest, run on the sheet being edited; what goes wrong is said in the status message.</summary>
    private async Task RaiseOnSheetAsync(string name, Dictionary<string, object?> fields)
    {
        if (system == null || actor == null || resolver == null || !SheetEvents.Handles(system, name) || !SystemMoments.RunsHandler(system, editSheet)) return;
        try
        {
            var raised = SheetEvents.Raise(system, resolver, editSheet, new SheetEvent(name, fields), actor.Id, linked: linkedSheets);
            await SayLeft(raised.Applied.Left);
        }
        catch (SheetEventException ex)
        {
            flash = Flash.Error(L["Actor.Sheet.RollFailed", ex.Message]);
        }
    }

    private async Task RunAtTableAsync(CampaignRuntime live, IRuntimeCommand command, string moment)
    {
        flash = null;
        var before = new Dictionary<string, object>(editSheet);
        var (done, problem) = await SendFromSheetAsync(live, command);
        if (problem != null) flash = problem;
        if (!done) return;

        OfferChoicesAfter(moment);
        if (problem == null) SayMoment(moment, before);
        Reevaluate();
    }

    /// <summary>Sends a command that may move this sheet's counters (a rest, a roll the system answers) to the live table, then takes the table's numbers for them as the
    /// sheet's own (and as what it was loaded with, so saving does not merge them as an edit made here).</summary>
    private async Task<(bool Done, Flash? Problem)> SendFromSheetAsync(CampaignRuntime live, IRuntimeCommand command)
    {
        // What the table held before the command: only the counters the command itself moves are taken, so an unsaved mark made here on
        // another counter (stress ticked a moment ago) is kept for the save to merge.
        // A track the sheet never stored counts too: a new character's Luck starts at none.
        var keys = editSheet.Keys.Union(system == null ? [] : SheetLayout.KindOf(system, editSheet)?.Tracks.Select(track => track.Key) ?? []).ToList();
        var atTable = actor == null ? null : live.Snapshot.Actor(actor.Id);
        var was = keys.ToDictionary(k => k, k => atTable?.Pool(k), StringComparer.Ordinal);
        var (done, problem) = await live.TrySendAsync(command, L, Logger);
        if (!done || actor == null || live.Snapshot.Actor(actor.Id) is not { } state) return (done, problem);
        var moved = false;
        foreach (var key in keys)
        {
            if (state.Pool(key) is not { } value || was[key] == value) continue;
            editSheet[key] = (long)value;
            loadedSheet[key] = (long)value;
            baselineSheet[key] = (long)value;
            moved = true;
        }

        if (moved) Reevaluate();
        return (done, problem);
    }

    /// <summary>Says, in the status message, what the moment brought back (or that it had nothing to bring).</summary>
    private void SayMoment(string moment, IReadOnlyDictionary<string, object> before)
    {
        var name = SystemMoments.Find(system, moment)?.Label ?? MomentName(moment);
        var changed = SystemMoments.WhatChanged(system, before, editSheet);
        flash = Flash.Info(changed.Count > 0 ? L["Actor.Moments.Done", name, string.Join(", ", changed)] : L["Actor.Moments.Nothing", name]);
    }

    /// <summary>A row option's name and text in the reader's language: the sheet stores the row's name as its entry writes it.</summary>
    private (string Name, string? Description) ChoiceOptionText(PendingChoice choice, ChoiceOption option) =>
        ContentRegistry.Row(choice.Feature.Source, option.Key, L.Culture.Name);

    private string MomentName(string moment) => SlotTracker.RestName(system, moment);

    // The choices the last rest says may be changed now, and those the sheet shows open for it.
    private List<(string Key, string Label)> restChoices = new();
    private string? restMoment;
    private readonly HashSet<string> openChoices = new(StringComparer.Ordinal);

    /// <summary>Shows the choice stored under <paramref name="key"/> open: its tab (where the choices are shown), the picker unfolded, its first control focused.</summary>
    private void OpenChoice(string key)
    {
        openChoices.Add(key);
        // A pick list of the sheet's kind with a changesOn (a familiar's abilities) is shown by its own list widget, not by the choices' tab.
        var list = KindList(key);
        if (list == null) OpenTabWith(w => Is(w, Rules?.Skills != null ? "skills" : "features"), ActiveTab);
        else if (LinkWidgets.TabOfList(Layout, list.Key) is { } tab) OpenTab(tab);
        else OpenTabWith(w => w.Key == list.Key, ActiveTab);
        pendingRule = key;
    }

    /// <summary>The pick list of the sheet's kind stored under <paramref name="key"/>, if it is one.</summary>
    private PickListDefinition? KindList(string key) =>
        system == null ? null : SheetLayout.KindOf(system, editSheet)?.Lists.FirstOrDefault(l => l.Key == key);

    // A link from the table (a card, the party rest) names a choice in the address: #choice-… opens it once the sheet is evaluated.
    private bool fragmentHandled;

    private void OpenChoiceFromAddress()
    {
        if (fragmentHandled || evaluation == null) return;
        fragmentHandled = true;
        var fragment = Nav.ToAbsoluteUri(Nav.Uri).Fragment.TrimStart('#');
        if (!fragment.StartsWith("choice-", StringComparison.Ordinal)) return;
        var choice = evaluation.PendingChoices.Concat(evaluation.MadeChoices).FirstOrDefault(c => ChoicePicker.AnchorFor(c.Key) == fragment);
        var list = choice != null || system == null ? null : LinkWidgets.ListAnchoredAt(system, editSheet, fragment);
        if (choice != null || list != null)
        {
            OpenChoice(choice?.Key ?? list!.Key);
            StateHasChanged();
        }
    }

    private void OfferChoicesAfter(string moment)
    {
        restMoment = moment;
        restChoices = SheetRuleEngine.ChoicesToChangeAfter(editSheet, moment).ToList();
        openChoices.Clear();
        foreach (var (key, _) in restChoices) openChoices.Add(key);
    }

    /// <summary>The spell a preparing caster puts into one of its slots (<see cref="PreparedSlot.SpellKey"/>); none empties the slot. The slot's spent counter is left as it is.</summary>
    private void PrepareSlot((string Key, string? SpellId) change)
    {
        if (change.SpellId == null) editSheet.Remove(change.Key);
        else editSheet[change.Key] = change.SpellId;
        Reevaluate();
    }

    private void TradeSlots((string Key, int? Given) change)
    {
        if (change.Given is { } level) editSheet[change.Key] = (long)level;
        else editSheet.Remove(change.Key);
        Reevaluate();
    }

    private void AdjustSlot((string Key, int Delta, string Label) change)
    {
        var maxKey = SystemDefinition.PoolMaxKey(system, change.Key);
        var max = YamlValues.GetInt(editSheet, maxKey) ?? 0;
        var current = YamlValues.GetInt(editSheet, change.Key) ?? max;
        var next = Math.Clamp(current + change.Delta, 0, max);
        editSheet[change.Key] = (long)next;

        // A prepared slot's counter moves its level's count (slots_2_s1 moves slots_2) by what it really moved, as the table's command does.
        if (next != current && !change.Key.EndsWith("_Max", StringComparison.Ordinal)
            && Rules?.SlotPools.FirstOrDefault(p => p.TryPrepared(change.Key, out _, out _)) is { } rule && rule.TryPrepared(change.Key, out var level, out _))
        {
            var levelKey = rule.KeyFor(level);
            var levelMax = YamlValues.GetInt(editSheet, rule.MaxKeyFor(level)) ?? 0;
            editSheet[levelKey] = (long)Math.Clamp((YamlValues.GetInt(editSheet, levelKey) ?? levelMax) + next - current, 0, levelMax);
        }
    }

    /// <summary>An action's cost spent on the sheet being edited: refused, changing nothing, when the pool has less left than it
    /// costs (an unset pool is full), as the table refuses it.</summary>
    private Task<bool> SpendOnSheet((string Key, int Delta, string Label) change)
    {
        // At the live table the spend is the table's command, as on a table card; the sheet takes the table's number (and the merge's baseline too).
        if (actor != null && TableOfActor() is { } live) return SpendAtTableAsync(live, change);

        // A feature's counter may have no maximum on the sheet yet; its own maximum counts then, as the panel reads it.
        var max = YamlValues.GetInt(editSheet, SystemDefinition.PoolMaxKey(system, change.Key))
                  ?? evaluation?.Counters.FirstOrDefault(c => c.Key == change.Key)?.Max ?? 0;
        var current = Math.Clamp(YamlValues.GetInt(editSheet, change.Key) ?? max, 0, Math.Max(max, 0));
        if (change.Delta < 0 && current + change.Delta < 0) return Task.FromResult(false);
        AdjustSlot(change);
        StateHasChanged(); // the panel's callback is not the sheet's, so the sheet re-renders itself to show the spend
        return Task.FromResult(true);
    }

    private async Task<bool> SpendAtTableAsync(CampaignRuntime live, (string Key, int Delta, string Label) change)
    {
        var spent = await RollBonusLive.SpendAsync(live, actor!.Id, change, editSheet, loadedSheet, baselineSheet);
        if (spent) StateHasChanged();
        return spent;
    }

    private bool healing;

    /// <summary>One use of a feature that heals (<see cref="FeatureCounter.Heals"/>): spent, rolled where the sheet's rolls go, and added to the hit points, at the live table when there is one.</summary>
    private async Task HealFromAsync(FeatureCounter counter)
    {
        if (healing || actor == null || counter.Heals is not { } heals) return;
        healing = true;
        try
        {
            if (!await UseAbilityAsync(new AbilityUse(AbilityRef.Of(counter.Feature), (counter.Key, -1, counter.Label))))
            {
                flash = Flash.Error(L["Actor.Bonus.CannotPay"]);
                return;
            }

            var amount = 0;
            if (SheetAction.HasDice(heals))
            {
                await RollExpressionAsync(heals, L["Actor.Actions.RollHealing", BonusNames.Source(counter.Label)], about: EventMessage.Of("Roll.Name.Healing", EventTerm.Source(counter.Label)));
                if (lastRoll == null) return;
                amount = lastRoll.Total;
            }
            else
            {
                amount = int.Parse(heals, System.Globalization.CultureInfo.InvariantCulture);
            }

            amount = Math.Max(1, amount);
            var pool = SystemDefinition.PrimaryKeyOf(system);
            if (TableOfActor() is { } live)
            {
                IRuntimeCommand given = counter.HealsTemporary
                    ? new GrantTemporaryHitPointsCommand(actor.Id, amount, string.Empty)
                    : new ApplyHealingCommand(actor.Id, pool, amount, string.Empty);
                var (_, problem) = await SendFromSheetAsync(live, given);
                if (problem != null) flash = problem;
                return;
            }

            if (counter.HealsTemporary)
            {
                // Temporary hit points do not add up: the higher number stays.
                var temporary = SystemDefinition.TemporaryKeyOf(system);
                editSheet[temporary] = (long)Math.Max(YamlValues.GetInt(editSheet, temporary) ?? 0, amount);
                Reevaluate();
                return;
            }

            var max = YamlValues.GetInt(editSheet, SystemDefinition.PoolMaxKey(system, pool)) ?? 0;
            editSheet[pool] = (long)Math.Min(max, (YamlValues.GetInt(editSheet, pool) ?? max) + amount);
            Reevaluate();
        }
        finally
        {
            healing = false;
        }
    }

    // A rest is one rest wherever its button is: it refills the slot pools and the feature counters that name it.
    private Task RestFeatures(string rest) =>
        RestSlots((rest, editSheet.Keys.Where(k => !k.EndsWith("_Max", StringComparison.Ordinal)
            && Rules?.SlotPools.Any(p => p.Owns(k) && p.RecoversOn.Contains(rest, StringComparer.OrdinalIgnoreCase)) == true).ToList()));

    private async Task RestSlots((string Name, List<string> Keys) rest)
    {
        // At the live table the rest is the table's command (it refills, logs and can be undone); the sheet then takes the table's numbers.
        if (actor != null && TableOfActor() is { } live)
        {
            await RunAtTableAsync(live, new RestCommand(actor.Id, rest.Name, rest.Keys), rest.Name);
            return;
        }

        if (system == null || resolver == null) return;
        flash = null;
        SheetRest.Take(system, resolver, editSheet, rest.Name, rest.Keys, actor?.Kind == ActorKind.PlayerCharacter, linkedSheets);
        RefillFeatureCounters(rest.Name);
        await RaiseOnSheetAsync("rest", new Dictionary<string, object?>(StringComparer.Ordinal) { ["name"] = rest.Name });
        RunScripts(AbilityScripts.OnMoment, new Dictionary<string, object?> { ["name"] = rest.Name });
        OfferChoicesAfter(rest.Name);
        Reevaluate();
        flash ??= Flash.Info(L["Actor.Sheet.SlotsRefilled", SlotTracker.RestName(system, rest.Name)]);
        SayScripts();
    }

    /// <summary>Refills the feature counters whose refill rules name <paramref name="moment"/> by those rules: all, a part, or
    /// dice rolled here and shown as any roll is. (At a live table the rest command does this and logs it.)</summary>
    private void RefillFeatureCounters(string moment)
    {
        foreach (var key in editSheet.Keys.Where(SheetRuleEngine.IsUsesKey).ToList())
        {
            var rules = FeatureRecovery.For(editSheet, key, moment);
            if (rules.Count == 0 || YamlValues.GetInt(editSheet, key + SheetRuleEngine.UsesMaxSuffix) is not { } max) continue;
            var label = SheetRuleEngine.UsesLabel(editSheet, key);
            var outcome = FeatureRecovery.Apply(rules, YamlValues.GetInt(editSheet, key) ?? max, max, dice =>
            {
                var rolled = RuntimeManager.DiceRollerFor(campaign?.SystemId ?? string.Empty).Roll(dice);
                lastRoll = new RollLogEntry { ActorId = actor?.Id ?? string.Empty, RollerUserId = currentUserId ?? string.Empty, Expression = dice, Result = rolled.ToString(), Total = rolled.Total, Label = label, Kept = rolled.Kept.ToList(), Dropped = rolled.Dropped.ToList(), Modifier = rolled.Modifier, CheckDieIndex = rolled.CheckDieIndex };
                lastRollShared = false;
                return rolled.Total;
            });
            editSheet[key] = (long)outcome.Value;
        }
    }
}
