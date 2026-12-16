using Codex.Rules;

namespace Codex.Runtime;

/// <summary>Why a waive or a lift did nothing (<see cref="WaiveConditionCommand.Failed"/>).</summary>
public enum WaiveFailure
{
    /// <summary>It was done.</summary>
    None,

    /// <summary>The one asking is not the GM.</summary>
    NotAllowed,

    /// <summary>The system derives no such condition, or the creature is not at the table.</summary>
    NotDerivable,

    /// <summary>The sheet already held what was asked: nothing changed.</summary>
    Unchanged
}

/// <summary>
/// Sets aside a condition the creature's sheet works out by itself (<see cref="SheetConditions.Derivable"/>: Encumbered, from what is carried), with an optional reason.
/// It brings no modifiers and implies nothing while it is waived, but stays on the sheet and at the table marked as waived. GM only (<paramref name="AsGm"/>): anyone
/// else is refused, and the refusal is logged. The waive lasts until the GM lifts it (<see cref="LiftWaiveCommand"/>); the numbers ending the condition do not end it.
/// It writes one sheet key (<see cref="SheetModel.WaivedConditionsKey"/>) and what the conditions then grant the creature's Number fields, and undo takes back exactly those.
/// </summary>
public sealed record WaiveConditionCommand(string ActorId, string Condition, string? Reason, string UserId, bool AsGm = false) : IUndoableCommand
{
    public IReadOnlyCollection<string> AffectedActorIds { get; } = new[] { ActorId };

    public string UndoKind => "ConditionWaive";

    /// <summary>Once applied: why nothing was done, or <see cref="WaiveFailure.None"/>.</summary>
    public WaiveFailure Failed { get; private set; }

    private string _name = Condition;
    private string? _reason;

    public void Apply(CampaignRuntime runtime)
    {
        if (!AsGm)
        {
            Failed = WaiveFailure.NotAllowed;
            return;
        }

        if (ConditionWaive.Resolve(runtime, ActorId, Condition) is not { } found)
        {
            Failed = WaiveFailure.NotDerivable;
            return;
        }

        _name = found.Name;
        _reason = SheetConditions.CleanReason(Reason);
        if (!SheetConditions.SetWaived(found.Doc.Sheet, _name, _reason))
        {
            Failed = WaiveFailure.Unchanged;
            return;
        }

        runtime.SheetKeyWritten(ActorId, SheetModel.WaivedConditionsKey);
        runtime.SettleSheet(ActorId);
    }

    public SessionEvent Describe(CampaignRuntime runtime)
    {
        var actor = runtime.ActorTerm(ActorId);
        var condition = EventTerm.Condition(_name);
        var message = Failed switch
        {
            WaiveFailure.NotAllowed => EventMessage.Of("Condition.WaiveRefused", EventTerm.Condition(Condition), actor),
            WaiveFailure.NotDerivable => EventMessage.Of("Condition.WaiveUnavailable", EventTerm.Condition(Condition), actor),
            WaiveFailure.Unchanged => EventMessage.Of("Condition.WaiveUnchanged", condition, actor),
            _ => _reason == null
                ? EventMessage.Of("Condition.Waived", EventTerm.User(UserId), condition, actor)
                : EventMessage.Of("Condition.WaivedBecause", EventTerm.User(UserId), condition, actor, _reason)
        };
        return SessionEvent.From(UndoKind, new[] { message }, new[] { ActorId });
    }
}

/// <summary>Lifts the waive of a derived condition (<see cref="WaiveConditionCommand"/>): if the numbers still bring it, it applies again. GM only; the sheet key and the
/// Number fields it moves are taken back by undo as they are put.</summary>
public sealed record LiftWaiveCommand(string ActorId, string Condition, string UserId, bool AsGm = false) : IUndoableCommand
{
    public IReadOnlyCollection<string> AffectedActorIds { get; } = new[] { ActorId };

    public string UndoKind => "ConditionWaive";

    /// <summary>Once applied: why nothing was done, or <see cref="WaiveFailure.None"/>.</summary>
    public WaiveFailure Failed { get; private set; }

    private string _name = Condition;

    public void Apply(CampaignRuntime runtime)
    {
        if (!AsGm)
        {
            Failed = WaiveFailure.NotAllowed;
            return;
        }

        if (ConditionWaive.Resolve(runtime, ActorId, Condition) is not { } found)
        {
            Failed = WaiveFailure.NotDerivable;
            return;
        }

        _name = found.Name;
        if (!SheetConditions.LiftWaived(found.Doc.Sheet, _name))
        {
            Failed = WaiveFailure.Unchanged;
            return;
        }

        runtime.SheetKeyWritten(ActorId, SheetModel.WaivedConditionsKey);
        runtime.SettleSheet(ActorId);
    }

    public SessionEvent Describe(CampaignRuntime runtime)
    {
        var actor = runtime.ActorTerm(ActorId);
        var message = Failed switch
        {
            WaiveFailure.NotAllowed => EventMessage.Of("Condition.WaiveRefused", EventTerm.Condition(Condition), actor),
            WaiveFailure.NotDerivable => EventMessage.Of("Condition.WaiveUnavailable", EventTerm.Condition(Condition), actor),
            WaiveFailure.Unchanged => EventMessage.Of("Condition.WaiveUnchanged", EventTerm.Condition(_name), actor),
            _ => EventMessage.Of("Condition.WaiveLifted", EventTerm.User(UserId), EventTerm.Condition(_name), actor)
        };
        return SessionEvent.From(UndoKind, new[] { message }, new[] { ActorId });
    }
}

internal static class ConditionWaive
{
    /// <summary>The creature's document and the derived condition <paramref name="condition"/> names (as the system writes it), or null when the creature is not at the table
    /// or the system derives no such condition.</summary>
    internal static (string Name, ActorDocument Doc)? Resolve(CampaignRuntime runtime, string actorId, string condition)
    {
        if (runtime.System is not { } system || runtime.GetActorDocument(actorId) is not { } doc) return null;
        var name = SheetConditions.Derivable(system).FirstOrDefault(n => string.Equals(n, condition?.Trim(), StringComparison.OrdinalIgnoreCase));
        return name == null ? null : (name, doc);
    }
}
