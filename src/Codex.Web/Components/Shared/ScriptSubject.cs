using Codex.Plugin.Abstractions;
using Codex.Web.Components.Campaign;

namespace Codex.Web.Components.Shared;

/// <summary>What a script being written belongs to, for trying it (<see cref="ScriptTry"/>). The homebrew form cascades it for the entry it has open.</summary>
/// <param name="Entry">The entry as it is being edited; asked for when the script is tried.</param>
/// <param name="Ability">The ability's name in it; empty when the entry is one ability itself.</param>
/// <param name="Row">The ability's own fields, for one its name does not find.</param>
public sealed record ScriptSubject(CampaignContext Campaign, Func<ContentEntry?> Entry, string Ability = "", IReadOnlyDictionary<string, object>? Row = null);
