using Codex.Plugin.Abstractions;
using Codex.Plugin.Abstractions.Dice;
using Codex.Rules;

namespace Codex.Runtime;

/// <summary>
/// The scripts of homebrew abilities at the live table (<see cref="AbilityScripts"/>): what happened to a creature is told to its own abilities after the system's rule,
/// and what they ask is done here, inside the change that set them off, so one Undo takes both back.
/// </summary>
internal static class TableScripts
{
    /// <summary>Tells <paramref name="actorId"/>'s abilities that something happened. Returns what to log, and nothing when no ability listens.</summary>
    public static TableEvents.Outcome Raise(CampaignRuntime runtime, string actorId, string function, IReadOnlyDictionary<string, object?>? fields = null, AbilityRef? only = null,
        IDiceSource? dice = null)
    {
        // What a script does (damage, say) comes back here on its way through the table's rules: those react to it, other abilities do not hear it.
        if (runtime.ScriptsRunning || runtime.System is not { } system || runtime.GetEntity(actorId) == null || runtime.GetActorDocument(actorId) == null) return TableEvents.Outcome.None;
        var host = new Host(runtime, system, actorId, dice ?? RandomDiceSource.Shared);
        runtime.ScriptsRunning = true;
        try
        {
            AbilityScripts.Raise(system, runtime.Resolver, function, fields ?? new Dictionary<string, object?>(), host, only);
        }
        finally
        {
            runtime.ScriptsRunning = false;
        }

        if (host.Messages.Count > 0) runtime.KeepScriptLines(actorId, host.Messages);
        return new TableEvents.Outcome(host.Messages, host.Touched.ToList());
    }

    /// <summary>Two outcomes of one event as one; null when neither is there.</summary>
    public static TableEvents.Outcome? Join(TableEvents.Outcome? first, TableEvents.Outcome second) =>
        second.Messages.Count == 0 && second.Touched.Count == 0 ? first
            : first == null ? second
            : first with { Messages = first.Messages.Concat(second.Messages).ToList(), Touched = first.Touched.Concat(second.Touched).Distinct().ToList() };

    private sealed class Host(CampaignRuntime runtime, SystemDefinition system, string actorId, IDiceSource dice) : IAbilityScriptHost
    {
        private CampaignRuntime.ActorState? _before;
        private int _messagesBefore;

        public List<EventMessage> Messages { get; } = new();
        public HashSet<string> Touched { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, object> Sheet() => runtime.LiveSheetOf(runtime.GetActorDocument(actorId)!);
        public ILinkedSheets? Linked => runtime.LinkedFor(runtime.GetActorDocument(actorId)?.Sheet);

        public AbilityScriptFight? Encounter => runtime.ActiveEncounter is { Participants.Count: > 0 } fight
            ? new AbilityScriptFight(fight.Round, fight.TurnIndex >= 0 && fight.TurnIndex < fight.Participants.Count && fight.Participants[fight.TurnIndex].ActorId == actorId) : null;

        public int Roll(int sides) => dice.Roll(sides);

        public void Begin()
        {
            _before = runtime.StateOf(actorId);
            _messagesBefore = Messages.Count;
        }

        public void Commit() { }

        public void Cancel()
        {
            if (_before != null) runtime.RestoreState(actorId, _before);
            Messages.RemoveRange(_messagesBefore, Messages.Count - _messagesBefore);
        }

        public void Apply(SheetIntent intent, string? pool) => Follow(TableEvents.Do(runtime, actorId, intent, pool));

        public void Damage(int amount, string? type) => Run(new ApplyDamageCommand(actorId, SystemDefinition.PrimaryKeyOf(system), amount, string.Empty, type));
        public void Heal(int amount) => Run(new ApplyHealingCommand(actorId, SystemDefinition.PrimaryKeyOf(system), amount, string.Empty));

        public void Rolled(AbilityRef ability, string faces) => Add("Script.Rolled", ability, faces);
        public void Say(AbilityRef ability, string text) => Add("Script.Said", ability, text);
        public void Failed(AbilityRef ability, string why) => Add("Script.Failed", ability, why);
        public void Skipped(AbilityRef ability) => Add("Script.Skipped", ability);
        public void Answered(AbilityRef ability, object? returned) => runtime.ScriptAnswered?.Invoke(ability, returned);

        private void Add(string key, AbilityRef ability, params object?[] rest)
        {
            Touched.Add(actorId);
            Messages.Add(EventMessage.Of(key, new object?[] { runtime.ActorTerm(actorId), EventTerm.Source(ability.Name) }.Concat(rest).ToArray()));
        }

        private void Run(IRuntimeCommand command)
        {
            command.Apply(runtime);
            Messages.AddRange(command.Describe(runtime).Parts);
            Touched.UnionWith(command.AffectedActorIds);
        }

        private void Follow(TableEvents.Outcome outcome)
        {
            if (outcome.Failed is { } failed) throw new SheetEventException(failed);
            Messages.AddRange(outcome.Messages);
            Touched.UnionWith(outcome.Touched);
        }
    }
}
