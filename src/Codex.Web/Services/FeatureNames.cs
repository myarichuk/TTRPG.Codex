using Codex.Plugin.Abstractions;

namespace Codex.Web.Services;

/// <summary>
/// What a class feature is called in the reader's language, for the name a feature counter is logged under. The name is the feature's own English name, matched whole (never
/// split into parts) against the entries and entry rows a feature can come from: only the entry types the system's feature sources read (an actor field's, a list's) and, where a
/// source reads the rows of a property (<c>features</c>, <c>traits</c>), those rows. An item or a spell with the same name is not a feature and never lends its translation. When
/// two such candidates share the English name and are named differently in the reader's language (or one is not translated), the name stays as it is.
/// </summary>
public sealed class FeatureNames
{
    private readonly Lazy<Dictionary<string, HashSet<string>>> _index;

    public FeatureNames(IContentRegistry? registry, SystemDefinition? system, string? culture)
    {
        _index = new Lazy<Dictionary<string, HashSet<string>>>(() => Build(registry, system, culture));
    }

    /// <summary>The translated name of the feature called <paramref name="english"/>, or null when there is none or it is not unambiguous.</summary>
    public string? Translate(string english) =>
        _index.Value.TryGetValue(english, out var shown) && shown.Count == 1 && shown.First() is { } only && !string.Equals(only, english, StringComparison.Ordinal) ? only : null;

    private static Dictionary<string, HashSet<string>> Build(IContentRegistry? registry, SystemDefinition? system, string? culture)
    {
        var names = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        if (registry == null || system == null || string.IsNullOrWhiteSpace(culture) || !registry.IsLocalized(culture)) return names;

        foreach (var (type, property) in Sources(system))
        {
            foreach (var entry in registry.GetEntries(system.Id, type).ToList())
            {
                var shown = registry.Localize(entry, culture);
                if (property == null)
                {
                    Add(names, entry.Name, shown.Name);
                    continue;
                }

                if (Rows(entry, property) is not { } original || Rows(shown, property) is not { } translated || original.Count != translated.Count) continue;
                for (var i = 0; i < original.Count; i++) Add(names, original[i], translated[i]);
            }
        }

        return names;
    }

    // The entry types the system's feature sources read, and the property whose rows are the features (null: the entry is itself one feature).
    private static IEnumerable<(string Type, string? Property)> Sources(SystemDefinition system)
    {
        var found = new HashSet<(string, string?)>();
        if (system.SheetRules is { } rules)
        {
            foreach (var source in rules.Features)
            {
                var type = source.Field != null ? system.ActorFields.FirstOrDefault(f => f.Key == source.Field)?.TargetEntityType
                    : source.List != null ? rules.Lists.FirstOrDefault(l => l.Key == source.List)?.TargetEntityType : null;
                if (!string.IsNullOrWhiteSpace(type)) found.Add((type, source.Property));
            }
        }

        foreach (var kind in system.SheetKinds)
        {
            foreach (var source in kind.Features.Where(s => s.Link == null && s.List != null))
            {
                if (kind.Lists.FirstOrDefault(l => l.Key == source.List)?.Type is { Length: > 0 } type) found.Add((type, source.Property));
            }
        }

        return found;
    }

    // An English name shared by two candidates whose shown names differ (or one of which is untranslated) is ambiguous: both shown names stay in the set, so it is not used.
    private static void Add(Dictionary<string, HashSet<string>> names, string? english, string? shown)
    {
        if (string.IsNullOrWhiteSpace(english)) return;
        if (!names.TryGetValue(english, out var set)) names[english] = set = new HashSet<string>(StringComparer.Ordinal);
        set.Add(string.IsNullOrWhiteSpace(shown) ? english : shown);
    }

    private static List<string?>? Rows(ContentEntry entry, string property)
    {
        if (!entry.Properties.TryGetValue(property, out var value) || value is string || value is not IEnumerable<object> rows) return null;
        var names = new List<string?>();
        foreach (var row in rows)
        {
            if (row is not IDictionary<string, object> map) return null;
            names.Add(map.TryGetValue("name", out var name) ? name as string : null);
        }

        return names;
    }
}
