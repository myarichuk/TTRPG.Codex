using Codex.Rules;
using Codex.Rules.Components;

namespace Codex.Runtime;

/// <summary>
/// The <c>damaged</c> and <c>healed</c> events: raised after the table's own vitals rules took damage or healing, so a system can
/// follow a blow with rules of its own (a wound, a condition at half hit points) without replacing the built-in damage the way a
/// <c>damage</c> or <c>heal</c> handler does. The system's handler for the name hears it first, when it declares one, then the creature's own abilities
/// (<see cref="AbilityScripts"/>).
/// </summary>
internal static class AfterDamageEvents
{
    /// <summary>The pool's number now; 0 when the creature has none.</summary>
    public static int Pool(CampaignRuntime runtime, string actorId, string key) =>
        runtime.GetEntity(actorId) is { } e && e.Has<ResourcePoolComponent>() ? e.Get<ResourcePoolComponent>().Get(key) : 0;

    /// <summary>Raises <c>damaged</c> when something was dealt; null when nothing was, or nobody listens.
    /// <c>before</c> is the pool before the blow, <c>after</c> and <c>max</c> are read now. <paramref name="save"/> is the outcome key
    /// of the creature's own save when the damage came from one.</summary>
    public static TableEvents.Outcome? Damaged(CampaignRuntime runtime, string actorId, string pool, int before, int amount, int dealt, int absorbed,
        bool critical, string? save, string source, string? damageType, bool wentDown, bool died, bool nonlethal = false, string? location = null)
    {
        if (dealt <= 0) return null;
        var fields = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["amount"] = (double)amount,
            ["dealt"] = (double)dealt,
            ["absorbed"] = (double)absorbed,
            ["critical"] = critical,
            ["source"] = source,
            ["pool"] = pool,
            ["before"] = (double)before,
            ["after"] = (double)Pool(runtime, actorId, pool),
            ["max"] = (double)Pool(runtime, actorId, TableRules.MaxKeyOf(runtime, pool)),
            ["wentDown"] = wentDown,
            ["died"] = died
        };
        if (nonlethal) fields["nonlethal"] = true;
        // Whether the creature is a player character: the same test the table's vitals rules use for who is knocked out instead of dying at zero.
        fields["player"] = runtime.GetActorDocument(actorId)?.Kind == ActorKind.PlayerCharacter;
        if (!string.IsNullOrWhiteSpace(save)) fields["save"] = save;
        if (!string.IsNullOrWhiteSpace(damageType)) fields["damageType"] = damageType;
        if (location != null) fields["location"] = location;
        return Tell(runtime, actorId, "damaged", AbilityScripts.OnDamaged, fields);
    }

    /// <summary>Raises <c>healed</c> when something was healed on a creature that was not dead; null when nothing was, or nobody listens.</summary>
    public static TableEvents.Outcome? Healed(CampaignRuntime runtime, string actorId, string pool, int before, int amount, HealReport report, string source)
    {
        if (report.Healed <= 0 || report.WasDead) return null;
        return Tell(runtime, actorId, "healed", AbilityScripts.OnHealed, new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["amount"] = (double)amount,
            ["healed"] = (double)report.Healed,
            ["source"] = source,
            ["pool"] = pool,
            ["before"] = (double)before,
            ["after"] = (double)Pool(runtime, actorId, pool),
            ["max"] = (double)Pool(runtime, actorId, TableRules.MaxKeyOf(runtime, pool)),
            ["revived"] = report.Revived
        });
    }

    private static TableEvents.Outcome? Tell(CampaignRuntime runtime, string actorId, string type, string function, IReadOnlyDictionary<string, object?> fields)
    {
        var system = TableEvents.Handles(runtime, type) ? TableEvents.Raise(runtime, actorId, new SheetEvent(type, fields)) : null;
        return TableScripts.Join(system, TableScripts.Raise(runtime, actorId, function, fields));
    }
}
