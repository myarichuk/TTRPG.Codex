using System.Text.Encodings.Web;
using System.Text.Json;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Components;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Runtime;

/// <summary>What happens to the character in a trial. <paramref name="Function"/> is one of <see cref="AbilityScripts.Functions"/>; the amount is for damage and healing, the type for
/// damage, and the moment for <see cref="AbilityScripts.OnMoment"/>.</summary>
public sealed record ScriptTrialEvent(string Function, int Amount = 0, string? DamageType = null, string? Moment = null, bool InFight = true);

/// <summary>What came of a trial.</summary>
/// <param name="Lines">The log's lines, in order: the event itself, what the system's rules did, and what the scripts did.</param>
/// <param name="Heard">The script was called and answered, whether or not its answer could be used.</param>
/// <param name="Returned">Its answer as JSON; null when it returned nothing.</param>
public sealed record ScriptTrialResult(IReadOnlyList<EventMessage> Lines, bool Heard, string? Returned)
{
    /// <summary>A script line that reports a problem.</summary>
    public static bool IsProblem(EventMessage line) => line.Key is "Script.Failed" or "Script.Skipped";
}

/// <summary>
/// Tries an ability's script on a copy of a character (docs/ABILITY_SCRIPTS_DESIGN.md, "Trying a script"): the event runs by the table's own commands on a table made for it alone, which
/// has nowhere to store anything and is gone afterwards.
/// </summary>
public static class ScriptTrial
{
    private const int MaxAnswerChars = 2_000;
    private static readonly JsonSerializerOptions Readable = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>A character of level 5 with 20 of 30 hit points, for a campaign that has none to try on.</summary>
    public static ActorDocument Sample(SystemDefinition system, string name)
    {
        var sheet = new Dictionary<string, object> { ["level"] = 5L };
        if (system.SheetKinds.Any(k => k.Kind == "character")) sheet["kind"] = "character";
        new SheetRuleEngine(system, NullEntryResolver.Instance).InitializeSheet(sheet);
        var health = SystemDefinition.PrimaryKeyOf(system);
        sheet[health] = 20L;
        if (system.MaxKeyOf(health) is { } max) sheet[max] = 30L;
        return new ActorDocument { Id = "sample", Kind = ActorKind.PlayerCharacter, OwnerUserId = "sample", Name = name, Sheet = sheet };
    }

    /// <param name="actor">The character as stored; it is copied, never changed.</param>
    /// <param name="actors">The campaign's actors, for the sheets the character links to.</param>
    public static async Task<ScriptTrialResult> RunAsync(SystemDefinition system, AbilityTrial library, ComponentRegistry registry, ActorDocument actor, ScriptTrialEvent happens,
        IEnumerable<ActorDocument>? actors = null)
    {
        var linked = ActorLinkedSheets.LinkedIds(actor.Sheet);
        var hero = Copy(actor);
        ActorSheetSync.ApplySheetToState(hero, system, registry);

        await using var table = new CampaignRuntime("trial", null, registry, NullLogger.Instance, system: system) { Resolver = library };
        table.Hydrate((actors ?? Array.Empty<ActorDocument>()).Where(a => a.Id != hero.Id && linked.Contains(a.Id)).Select(Copy).Prepend(hero));

        var evaluation = new SheetRuleEngine(system, library).EvaluateLive(table.LiveSheetOf(hero), table.LinkedFor(hero.Sheet));
        var tried = evaluation.Features.FirstOrDefault(library.Is);
        var ability = tried == null ? new AbilityRef(library.Entry.Id, library.Name) : AbilityRef.Of(tried);
        var counter = evaluation.Counters.FirstOrDefault(c => library.Is(c.Feature));
        // Full, so a character who has spent them can still try it.
        if (counter != null && table.GetEntity(hero.Id) is { } entity) entity.Get<ResourcePoolComponent>().Set(counter.Key, counter.Max);

        var heard = false;
        string? returned = null;
        table.ScriptAnswered = (who, answer) =>
        {
            if (who != ability) return;
            (heard, returned) = (true, answer == null ? null : Json(answer));
        };

        // Not by rolling initiative, which is a moment of its own that scripts hear.
        if (happens.InFight && !Is(happens.Moment, SystemMoments.Initiative) || happens.Function is AbilityScripts.OnTurnStart or AbilityScripts.OnTurnEnd)
            table.GetOrCreateEncounter().Participants.Add(new EncounterParticipant { ActorId = hero.Id });

        var health = SystemDefinition.PrimaryKeyOf(system);
        var spender = evaluation.Spenders.FirstOrDefault(s => library.Is(s.Feature) && s.Cost.Key != null);
        IRuntimeCommand command = happens.Function switch
        {
            AbilityScripts.OnDamaged => new ApplyDamageCommand(hero.Id, health, happens.Amount, string.Empty, string.IsNullOrWhiteSpace(happens.DamageType) ? null : happens.DamageType),
            AbilityScripts.OnHealed => new ApplyHealingCommand(hero.Id, health, happens.Amount, string.Empty),
            AbilityScripts.OnTurnStart or AbilityScripts.OnTurnEnd => new TurnCommand(hero.Id, happens.Function == AbilityScripts.OnTurnStart),
            AbilityScripts.OnMoment => Moment(system, table, hero.Id, happens.Moment ?? SystemMoments.Dawn),
            _ when counter != null => new AdjustResourceCommand(hero.Id, counter.Key, -1, counter.Label) { UseOf = ability },
            _ when spender != null => new AdjustResourceCommand(hero.Id, spender.Cost.Key!, -spender.Cost.Amount, spender.Cost.Label ?? spender.Cost.Key!) { UseOf = ability },
            _ => new UseAbilityCommand(hero.Id, ability)
        };
        await table.EnqueueAsync(command);
        return new ScriptTrialResult(command.Describe(table).Parts, heard, returned);
    }

    private static bool Is(string? a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    internal static IRuntimeCommand Moment(SystemDefinition system, CampaignRuntime table, string actorId, string moment) => SystemMoments.Find(system, moment)?.Kind switch
    {
        MomentKind.Rest => new RestCommand(actorId, moment, SystemMoments.SlotKeysRecoveredAt(system, table.GetEntity(actorId)!.Value.Get<ResourcePoolComponent>().Pools.Keys, moment)),
        MomentKind.Initiative => new SetInitiativeCommand(actorId, 10),
        _ => new MomentCommand(actorId, moment)
    };

    private static string Json(object answer)
    {
        var text = JsonSerializer.Serialize(answer, Readable);
        return text.Length > MaxAnswerChars ? text[..MaxAnswerChars] + "…" : text;
    }

    // The table writes to the sheet's and the state's own keys, and replaces what is under them, so a copy of each is enough.
    private static ActorDocument Copy(ActorDocument actor) => new()
    {
        Id = actor.Id, CampaignId = actor.CampaignId, Kind = actor.Kind, OwnerUserId = actor.OwnerUserId, Name = actor.Name, Visibility = actor.Visibility, SystemId = actor.SystemId,
        BlueprintId = actor.BlueprintId, Carried = actor.Carried, Sheet = new Dictionary<string, object>(actor.Sheet), State = new Dictionary<string, object>(actor.State)
    };

    /// <summary>The start or the end of the character's turn, without anyone else's.</summary>
    private sealed record TurnCommand(string ActorId, bool Starts) : IUndoableCommand
    {
        private readonly List<EventMessage> _said = new();

        public IReadOnlyCollection<string> AffectedActorIds { get; } = new[] { ActorId };
        public string UndoKind => "TurnAdvance";

        public void Apply(CampaignRuntime runtime)
        {
            if (runtime.ActiveEncounter is not { } fight || fight.Participants.FirstOrDefault(p => p.ActorId == ActorId) is not { } turn) return;
            var dealt = new List<SessionEvent>();
            var lines = Starts ? runtime.TurnStartEvents(turn, fight, null) : runtime.TurnEndEvents(turn, fight, null, dealt);
            _said.AddRange(dealt.SelectMany(d => d.Parts).Concat(lines));
        }

        public SessionEvent Describe(CampaignRuntime runtime) => SessionEvent.From("TurnAdvance", _said, new[] { ActorId });
    }
}
