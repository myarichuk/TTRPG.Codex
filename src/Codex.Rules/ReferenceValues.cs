namespace Codex.Rules;

/// <summary>
/// The one reader of a reference field that holds a list (<c>multiple: true</c>): a list of ids, an id, or ids joined by a bar, in any case of
/// letters, or an old typed name. Every reader of such a field goes through here, so the sheet form, the vault transfer, the review card and the
/// AI all read the same value the same way.
/// </summary>
public static class ReferenceValues
{
    /// <summary>One value of the field: what is stored, and the id it stands for (null when it matches no entry: free text, not a reference).</summary>
    public readonly record struct Item(string Raw, string? Id);

    /// <summary>The values a stored field holds: each item of a list, or the parts of a text joined by <c>|</c>; none for nothing. No lookup.</summary>
    public static List<string> Split(object? value)
    {
        IEnumerable<string> items = value switch
        {
            null => Array.Empty<string>(),
            string text => text.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            System.Collections.IEnumerable list => list.Cast<object?>().Select(o => o?.ToString()?.Trim() ?? string.Empty).Where(i => i.Length > 0),
            _ => new[] { value.ToString()?.Trim() ?? string.Empty }.Where(i => i.Length > 0)
        };
        return items.ToList();
    }

    /// <summary>The id <paramref name="raw"/> stands for among <paramref name="options"/>: an exact id first, then an id or a name in any case of
    /// letters; null when it matches none.</summary>
    public static string? Match(string raw, IEnumerable<(string Id, string Name)> options)
    {
        var all = options as IReadOnlyCollection<(string Id, string Name)> ?? options.ToList();
        if (all.Any(o => o.Id == raw)) return raw;
        foreach (var o in all)
        {
            if (string.Equals(o.Id, raw, StringComparison.OrdinalIgnoreCase)) return o.Id;
        }

        foreach (var o in all)
        {
            if (string.Equals(o.Name, raw, StringComparison.OrdinalIgnoreCase)) return o.Id;
        }

        return null;
    }

    /// <summary>The values of a stored field, each with the id it stands for (null for free text). Two that stand for one entry are one value, and
    /// the same text twice is one.</summary>
    public static List<Item> Resolve(object? value, IEnumerable<(string Id, string Name)> options)
    {
        var all = options.ToList();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<Item>();
        foreach (var raw in Split(value))
        {
            var id = Match(raw, all);
            if (seen.Add(id ?? raw)) result.Add(new Item(raw, id));
        }

        return result;
    }

    /// <summary>The entries of <paramref name="type"/> a resolver knows, as options (id, name).</summary>
    public static List<(string Id, string Name)> OptionsOf(IEntryResolver resolver, string type) =>
        resolver.Candidates(type).Select(e => (e.Id, e.Name)).ToList();
}
