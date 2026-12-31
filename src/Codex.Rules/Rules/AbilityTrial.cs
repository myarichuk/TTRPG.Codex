using Codex.Plugin.Abstractions;

namespace Codex.Rules;

/// <summary>
/// The library as it would be with one ability's script changed, to try that script before it is saved (docs/ABILITY_SCRIPTS_DESIGN.md, "Trying a script"). It hides the library's own
/// version of the entry, and a sheet that has not picked the ability gets it anyway (<see cref="SheetRuleEngine.CollectFeatures"/>).
/// </summary>
public sealed class AbilityTrial : IEntryResolver
{
    private readonly IEntryResolver _library;

    /// <param name="ability">The ability's name among those of <paramref name="entry"/>; empty when it is the entry itself.</param>
    /// <param name="row">The ability's own fields, for one <see cref="AbilityScripts.Abilities"/> does not list (an option of a choice) or can't tell from its namesakes.</param>
    public AbilityTrial(IEntryResolver library, SystemDefinition system, ContentEntry entry, string? ability, string script, IReadOnlyDictionary<string, object>? row = null)
    {
        _library = library;
        Script = script;
        var name = ability?.Trim() ?? string.Empty;
        Entry = new ContentEntry
        {
            Id = entry.Id, Type = entry.Type, SystemId = entry.SystemId, PackId = entry.PackId, Name = entry.Name, Description = entry.Description, Source = entry.Source,
            Properties = AbilityScripts.With(system, entry, name, script) ?? new Dictionary<string, object>(entry.Properties)
        };
        var found = AbilityScripts.Abilities(system, Entry).Where(a => a.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
        Row = new Dictionary<string, object>(found is [var only] ? only.Data : row?.ToDictionary(p => p.Key, p => p.Value) ?? new Dictionary<string, object>()) { [AbilityScripts.Key] = script };
        Name = name.Length > 0 ? name : entry.Name;
    }

    public ContentEntry Entry { get; }

    /// <summary>The script being tried.</summary>
    public string Script { get; }

    /// <summary>What the log calls the ability.</summary>
    public string Name { get; }

    internal IReadOnlyDictionary<string, object> Row { get; }

    /// <summary>Whether <paramref name="feature"/> is the ability being tried.</summary>
    public bool Is(ActiveFeature feature) => ReferenceEquals(feature.Source, Entry) && feature.Script == Script && feature.Name.EndsWith(Name, StringComparison.OrdinalIgnoreCase);

    private bool Hides(string type, string id) => Entry.Id.Length > 0 && Entry.Id == id && Entry.Type.Equals(type, StringComparison.OrdinalIgnoreCase);

    public ContentEntry? Resolve(string type, string id) => Hides(type, id) ? Entry : _library.Resolve(type, id);

    public IEnumerable<ContentEntry> Candidates(string type) => _library.Candidates(type).Select(e => Hides(type, e.Id) ? Entry : e);

    public IReadOnlySet<string> RulesOff => _library.RulesOff;
}
