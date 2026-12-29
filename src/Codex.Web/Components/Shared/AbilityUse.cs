using Codex.Rules;

namespace Codex.Web.Components.Shared;

/// <summary>A press of the Use button of an ability whose script hears it (<see cref="AbilityScripts.OnUsed"/>): the ability, and what it costs (a pool's key, minus the amount,
/// the log's label); no cost for one used at will.</summary>
public sealed record AbilityUse(AbilityRef Ability, (string Key, int Delta, string Label)? Cost);
