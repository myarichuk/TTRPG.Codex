using Codex.Plugin.Abstractions.Dice;
using Codex.Rules;
using Codex.Runtime;
using Codex.Web.Components.Shared;
using Codex.Web.Services;

namespace Codex.Web.Components.Pages;

/// <summary>Dice: a check, an action or a layout roll made from the sheet, the bonuses ticked for it, and rerolls.</summary>
public partial class ActorSheet
{
    /// <summary>The tray appears wherever the sheet has rolls to offer.</summary>
    private bool ShowTray => actor != null && access != null && Rules?.Skills != null && evaluation is { Skills.Count: > 0 };

    /// <summary>Rolls a d20 check with the sheet's bonus. During a session the roll goes into the
    /// table's shared log under this character; otherwise it is rolled and shown here only.</summary>
    private async Task RollAsync(RollRequest request)
    {
        // A skill, save or check against a number the roller gave says its degree; the number is for this roll only.
        var dc = system?.Dice.CheckRoll != null ? checkAgainst : null;
        checkAgainst = null;
        await RollWithBonusesAsync(CheckDie + Plus(request.Bonus), request.Label, RollBonusTray.SiteOf(engine, request.Kind, request.Key, null), request.AddSiteNumber, dc, kind: request.Kind, mode: rollMode, about: request.About);
    }

    // The number the next skill, save or attribute check is against, when the system grades checks (dice.checkRoll).
    private int? checkAgainst;

    /// <summary>The last roll's degree in words (against a DC, by the system's check roll); null when it has none.</summary>
    private string? LastRollOutcome => lastRoll?.Outcome is { } outcome ? DegreeWords.Of(L, system, outcome) ?? outcome : null;

    // The last roll's critical effect (the log keeps it canonical) in the reader's language.
    private ShownEffect ShowRollEffect(RollLogEffect effect) => CriticalEffectWords.Show(effect, system, ContentRegistry, L.Culture.Name);

    // ---- RollSpends: what the system offers on the last roll, when it is the table's (in the shared roll log). ----

    private RollLogEntry? sheetRollEntry;

    private IReadOnlyList<RollSpendChoice> SpendChoicesOf(RollLogEntry? roll)
    {
        if (roll == null || actor == null || access == null || !CanEdit) return Array.Empty<RollSpendChoice>();
        var live = RuntimeManager.TryGet(CampaignId);
        if (live?.ActiveSession == null || !live.HasActor(actor.Id)) return Array.Empty<RollSpendChoice>();
        // A companion's reroll is paid from its owner's pool: the owner's actor as the table holds it, which this viewer may edit when it is theirs (or they are the GM).
        var isDm = access.IsDm;
        RollSpendLender? LenderOf(string id) => noteActors.GetValueOrDefault(id) is { } lender && live.HasActor(id)
            ? new RollSpendLender(lender, live.Snapshot.Actor(id), isDm || lender.OwnerUserId == currentUserId) : null;
        return TableVisibility.SpendsOnSheet(system, live.Snapshot, roll, actor, isDm, CanEdit, LenderOf);
    }

    private string RerollRollText(RollLogEntry? roll) => roll == null ? string.Empty : $"{roll.Label ?? roll.Expression}, {roll.Total}";

    private async Task SpendOnRollAsync(RollLogEntry? roll, string key, int amount)
    {
        if (roll == null || actor == null || access == null || currentUserId == null) return;
        var live = RuntimeManager.TryGet(CampaignId);
        if (live?.ActiveSession == null) return;
        var command = new RollSpendCommand(actor.Id, roll.Id, key, currentUserId, access.IsDm, Amount: amount);
        var (done, problem) = await SendFromSheetAsync(live, command);
        if (problem != null) flash = done ? problem : Flash.Error(L["Actor.Sheet.RerollFailed"]);
        if (!done) return;

        if (command.Failed != RollSpendFailure.None || command.Standing is not { } standing)
        {
            flash = Flash.Error(command.Failed == RollSpendFailure.Short ? L["Combat.RerollShort"] : L["Actor.Sheet.RerollFailed"]);
            return;
        }

        var newStands = ReferenceEquals(standing, command.Made);
        if (ReferenceEquals(roll, lastRoll))
        {
            lastRoll = standing;
            lastRollShared = true;
        }

        if (ReferenceEquals(roll, sheetRollEntry))
        {
            if (newStands && command.Rolled != null) sheetRoll = command.Rolled;
            sheetRollEntry = standing;
            if (command.Made?.RerollOf != null) sheetRollNote = newStands ? L["Actor.Sheet.RerollAtTable"] : L["Actor.Sheet.RerollKept", standing.Total];
        }
        else if (!newStands)
        {
            flash = Flash.Info(L["Actor.Sheet.RerollKept", standing.Total]);
        }
    }

    /// <summary>An action's roll: an attack is a check like any other (the sheet's roll mode counts); damage is its own dice.</summary>
    private async Task RollActionAsync(ActionRoll roll)
    {
        if (roll.Offer is { } harm)
        {
            await OfferAsync(roll, harm);
            return;
        }

        await RollWithBonusesAsync(roll.Expression ?? CheckDie + Plus(roll.CheckBonus ?? 0), roll.Label, RollBonusTray.SiteOf(engine, roll.Kind, roll.Key, roll.Action), false, roll.Dc,
            // A Strike or its damage with a weapon that has the system's nonlethal trait is noted in the roll log, as on the table card.
            roll.Action is { } action && roll.Kind is RollKind.WeaponAttack or RollKind.Damage && system?.Vitals?.Nonlethal?.Marks(action.Entry.Properties) == true,
            roll.CriticalEffect, roll.Kind, roll.Action?.Critical, roll.Expression == null ? rollMode : null, roll.About, roll);
        criticalNext.After(system, roll, lastRoll);
    }

    // What only puts a condition on is the GM's to confirm at the table; away from one there is nobody to put it on, and the sheet says so.
    private async Task OfferAsync(ActionRoll roll, RollHarm harm)
    {
        if (actor == null || currentUserId == null) return;
        if (TableOfActor() is not { } live)
        {
            flash = Flash.Info(L["Actor.Sheet.OfferNoTable", roll.Label]);
            return;
        }

        var (done, problem) = await SendFromSheetAsync(live, new OfferConditionsCommand(actor.Id, currentUserId, roll.Label, harm) { About = roll.About });
        if (problem != null) flash = problem;
        else if (done) flash = Flash.Info(L["Actor.Sheet.OfferSent", roll.Label]);
    }

    // Whether the next damage roll is a critical hit's.
    private readonly CriticalNext criticalNext = new();

    private string CheckDie => system?.Dice.Check ?? "1d20";

    private static string Plus(int bonus) => bonus == 0 ? "" : bonus > 0 ? $"+{bonus}" : bonus.ToString();

    // The sheet's bonuses for the next roll (the tray's ticks) and the always-on dice join the roll; what a ticked one spends is paid first,
    // and a roll that cannot pay is not made. The ticks it took are cleared; one that did not fit stays.
    private async Task RollWithBonusesAsync(string expression, string label, RollSite? site, bool addNumber, int? dc = null, bool nonlethal = false, RollLogEffect? criticalEffect = null,
        RollKind? kind = null, int? criticalFrom = null, RollMode? mode = null, EventMessage? about = null, ActionRoll? action = null)
    {
        var built = rollBonuses.Build(engine, RulesSheet(), site, expression, label, addNumber, linkedSheets, BonusNames, mode);
        if (!await RollBonusTray.PayAsync(built.Applied, SpendOnSheet, BonusNames))
        {
            flash = Flash.Error(L["Actor.Bonus.CannotPay"]);
            return;
        }

        rollBonuses.Used(built.Applied);
        // What a ticked bonus spent may have emptied its pool: the boxes say so now, not at the next edit.
        bonusOffers = OptInsOfSheet();
        rollBonuses.Keep(bonusOffers);
        var critical = action == null ? null : criticalNext.Take(system, action, built.Expression);
        await RollExpressionAsync(critical ?? built.Expression, critical == null ? built.Label : L["Actor.Actions.CriticalLabel", built.Label], dc, nonlethal, criticalEffect, kind, criticalFrom,
            critical == null ? about : CriticalNext.About(about), built.Why, action?.HarmOf(system, critical != null));
        await EndBonusConditionsAsync(built.Applied);
    }

    // Every opt-in the sheet holds for a sheet-rules roll, for the tray.
    private IReadOnlyList<RollOptIn> OptInsOfSheet()
    {
        if (engine == null || Rules == null || (Rules.Actions.Count == 0 && Rules.Skills == null)) return Array.Empty<RollOptIn>();
        try
        {
            return engine.AllOptIns(RulesSheet(), linkedSheets);
        }
        catch (Exception ex) when (ex is FormulaException or InvalidOperationException)
        {
            return Array.Empty<RollOptIn>();
        }
    }

    // The advantages and disadvantages that hold on the sheet, for the roll-mode note.
    private IReadOnlyList<RollEdgeSource> EdgesOfSheet()
    {
        if (engine == null || Rules?.Skills == null) return Array.Empty<RollEdgeSource>();
        try
        {
            return engine.AllEdges(RulesSheet(), linkedSheets);
        }
        catch (Exception ex) when (ex is FormulaException or InvalidOperationException)
        {
            return Array.Empty<RollEdgeSource>();
        }
    }

    private async Task RollExpressionAsync(string expression, string label, int? dc = null, bool nonlethal = false, RollLogEffect? criticalEffect = null, RollKind? kind = null, int? criticalFrom = null,
        EventMessage? about = null, IReadOnlyList<EventMessage>? why = null, RollHarm? harm = null)
    {
        if (actor == null || currentUserId == null) return;
        var request = new RollRequest(label, 0);
        lastRoll = null;
        var live = RuntimeManager.TryGet(CampaignId);
        if (live?.ActiveSession != null)
        {
            var (done, problem) = await SendFromSheetAsync(live, new RollDiceCommand(expression, actor.Id, currentUserId, false, request.Label, dc, nonlethal, criticalEffect, CheckGrading.KindOf(kind), criticalFrom) { About = about, Why = why ?? Array.Empty<EventMessage>(), Harm = harm });
            if (problem != null) flash = problem;
            if (!done) return;
            lastRoll = TableVisibility.OwnLast(live.Snapshot.RollLog, actor.Id, request.Label, currentUserId);
            lastRollShared = lastRoll != null;
        }
        if (lastRoll == null || !lastRollShared)
        {
            var result = RuntimeManager.DiceRollerFor(campaign?.SystemId ?? string.Empty).Roll(expression);
            lastRoll = new RollLogEntry { ActorId = actor.Id, RollerUserId = currentUserId, Expression = expression, Result = result.ToString(), Total = result.Total, Label = request.Label, Kept = result.Kept.ToList(), Dropped = result.Dropped.ToList(), Modifier = result.Modifier, CheckDieIndex = result.CheckDieIndex };
            CheckGrading.Apply(lastRoll, system, resolver ?? NullEntryResolver.Instance, editSheet, dc, CheckGrading.KindOf(kind), criticalFrom);
            CheckGrading.AttachEffect(lastRoll, criticalEffect);
            lastRollShared = false;
        }
    }

    /// <summary>What a track change on the sheet left for the table (an overflow's question), said rather than dropped.</summary>
    private Task SayLeft(IReadOnlyList<SheetIntent> left)
    {
        var asks = left.Where(i => i.Kind == SheetEvents.AskKind).ToList();
        if (asks.Count > 0)
        {
            flash = Flash.Info(L["Actor.Sheet.TableAsks", string.Join("; ", asks.Select(a => string.Join(", ", (a.Fields.GetValueOrDefault("choices") as System.Collections.IEnumerable)?.Cast<object?>().Select(c => system?.DisplayValue(c?.ToString() ?? "") ?? c?.ToString()) ?? Array.Empty<string?>())))]);
        }

        return Task.CompletedTask;
    }

    /// <summary>A roll from the layout's roll widget, made on this sheet with the host's dice. What it asks of this sheet (a cost, a
    /// mark) is applied to the sheet being edited, to be saved with it; what it asks of others is said.</summary>
    private async Task RollDefinitionAsync(SheetRollRequest request)
    {
        if (system == null || resolver == null || actor == null || currentUserId == null) return;
        sheetRollNote = null;
        sheetRollEntry = null;

        // With the table live, the roll is the table's: made on the live sheet, in the shared roll log, its costs applied there.
        var live = RuntimeManager.TryGet(CampaignId);
        if (live?.ActiveSession != null && live.HasActor(actor.Id))
        {
            // A Strike made from the roll widget names its weapon as an input: noted as nonlethal when that weapon has the system's trait.
            var weaponId = request.Inputs.GetValueOrDefault("weapon")?.ToString();
            var nonlethal = !string.IsNullOrEmpty(weaponId) && resolver.Resolve("weapon", weaponId) is { } weapon && system.Vitals?.Nonlethal?.Marks(weapon.Properties) == true;
            var command = new MakeRollCommand(actor.Id, currentUserId, request, Nonlethal: nonlethal);
            var (done, problem) = await SendFromSheetAsync(live, command);
            if (problem != null) flash = problem;
            if (!done) return;
            sheetRoll = command.Rolled;
            sheetRollEntry = command.Entry;
            if (command.Failed != null) flash = Flash.Error(L["Actor.Sheet.RollFailed", command.Failed]);
            else sheetRollNote = L["Actor.Sheet.RollAtTable"];
            return;
        }

        try
        {
            sheetRoll = SheetRolls.Roll(system, resolver, editSheet, request, new RandomDiceSource(), linkedSheets);
        }
        catch (Exception ex) when (ex is RollException or FormulaException or InvalidOperationException)
        {
            sheetRoll = null;
            flash = Flash.Error(L["Actor.Sheet.RollFailed", ex.Message]);
            return;
        }

        var applied = SheetIntents.Apply(system, resolver, editSheet, sheetRoll.AllIntents(), linked: linkedSheets);
        var allLeft = applied.Left.ToList();
        // The system hears of a roll with an outcome here as it does at the table (a desperate action marks experience).
        if (sheetRoll.Outcome != null && SheetEvents.Handles(system, "rolled"))
        {
            try
            {
                allLeft.AddRange(SheetEvents.Raise(system, resolver, editSheet, SheetEvent.Rolled(system, sheetRoll), actor.Id, linked: linkedSheets).Applied.Left);
            }
            catch (SheetEventException ex)
            {
                flash = Flash.Error(L["Actor.Sheet.RollFailed", ex.Message]);
            }
        }

        var left = allLeft.Where(i => i.Kind != SheetEvents.AskKind).ToList();
        if (left.Count > 0) sheetRollNote = L["Actor.Sheet.RollLeft", left.Count];
        await SayLeft(allLeft);
        Reevaluate();
    }

    // What a ticked bonus ends (a condition it names, when the actor has it): the table's command at a live table, the sheet's own conditions otherwise.
    private async Task EndBonusConditionsAsync(IReadOnlyList<RollOptIn> applied)
    {
        if (actor == null || applied.All(o => o.Ends == null)) return;
        if (TableOfActor() is { } live)
        {
            try
            {
                await RollBonusLive.EndAtTableAsync(live, actor.Id, applied);
            }
            catch (Exception ex)
            {
                flash = TableSend.Problem(ex, L, Logger, nameof(RemoveStatusEffectCommand));
            }

            return;
        }

        if (system != null && resolver != null && RollBonusLive.EndOnSheet(system, resolver, editSheet, applied, actor.Id, linkedSheets)) Reevaluate();
    }
}
