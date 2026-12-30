using System.Text.Encodings.Web;
using System.Text.Json;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Systems;

namespace Codex.Persistence;

/// <summary>What one campaign changed in entries of its books (docs/ENTRY_CHANGES_DESIGN.md): one document a campaign, laid over the book's entries when the campaign reads them
/// (<see cref="EntryChanges.Apply"/>). The book's own entries, which every campaign of the server shares, are never touched.</summary>
public class EntryChangesDocument
{
    public static string IdFor(string campaignId) => "EntryChanges/" + campaignId;

    public string Id { get; set; } = string.Empty;
    public string CampaignId { get; set; } = string.Empty;
    public List<ChangedEntry> Entries { get; set; } = new();

    public ChangedEntry? Find(string type, string entryId) =>
        Entries.FirstOrDefault(e => string.Equals(e.Type, type, StringComparison.OrdinalIgnoreCase) && e.EntryId == entryId);
}

/// <summary>One changed entry. <see cref="Name"/> is what it was called when it was changed, to name it when its book is gone.</summary>
public class ChangedEntry
{
    public string Type { get; set; } = string.Empty;
    public string EntryId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public List<EntryChange> Changes { get; set; } = new();
}

/// <summary>One change: a field, or one row of a list found by its name. The values are kept as JSON text, so a number or a nested list comes back exactly as it was
/// whatever store or file it went through; null is "not there" (a row that was added, or taken out).</summary>
public class EntryChange
{
    /// <summary>A property's key, or <see cref="EntryChanges.Description"/> or <see cref="EntryChanges.Tags"/>.</summary>
    public string Field { get; set; } = string.Empty;

    /// <summary>The row's name in the book; null when the whole field was changed.</summary>
    public string? Row { get; set; }

    /// <summary>The book's value when the change was made. A later book that says something else is seen by comparing with this.</summary>
    public string? Was { get; set; }
    public string? Now { get; set; }

    /// <summary>The user who made it, and when: stamped by the repository.</summary>
    public string By { get; set; } = string.Empty;
    public DateTime At { get; set; }

    public object? Old() => EntryChanges.Read(Was);
    public object? New() => EntryChanges.Read(Now);
}

/// <summary>A change beside what the book says today. <see cref="Shown"/> is <see cref="Book"/> in the reader's language, where there is a translation.
/// <see cref="BookMoved"/>: the book's value is no longer the one the change was made on.</summary>
public sealed record EntryChangeView(EntryChange Change, object? Book, object? Shown, bool BookMoved);

/// <summary>Working out, applying and comparing the changes a campaign made to a book's entry. Pure: no store, no registry.</summary>
public static class EntryChanges
{
    public const string Description = "@description";
    public const string Tags = "@tags";

    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    internal static string? Write(object? value) => IsEmpty(value) ? null : JsonSerializer.Serialize(value, Json);

    internal static object? Read(string? json)
    {
        if (string.IsNullOrEmpty(json)) return null;
        try
        {
            return JsonSerializer.Deserialize<object>(json, CampaignExportService.ReadOptions);
        }
        catch (JsonException)
        {
            // Only a file edited by hand holds such a value; it is no reason for the entry not to open.
            return null;
        }
    }

    /// <summary>
    /// What a changed entry starts from: <paramref name="shown"/> (the book's entry in the reader's language) with the rows a translation left out put back, in the reader's language where its text has them. A creature's text that
    /// writes its whole stat block out again is left off, because it would go on saying the old numbers: the creature is drawn from its fields.
    /// </summary>
    public static ContentEntry Ground(ContentEntry book, ContentEntry shown, bool creature)
    {
        var ground = shown.Clone();
        var repeated = new Dictionary<string, List<IDictionary<string, object>>>();
        foreach (var (key, value) in book.Properties)
        {
            if (Rows(value) is not { Count: > 0 } rows) continue;
            if (book.Description != null && rows.All(r => NameOf(r) is { } name && book.Description.Contains(name, StringComparison.Ordinal))) repeated[key] = rows;
        }

        var translated = creature && repeated.Count > 0 ? TranslatedRows.Read(book, shown.Description, repeated) : [];
        foreach (var (key, value) in book.Properties)
        {
            if (Rows(value) is { Count: > 0 }) ground.Properties.TryAdd(key, translated.TryGetValue(key, out var rows) ? rows : value);
        }

        if (creature && repeated.Count > 0) ground.Description = null;
        return ground;
    }

    /// <summary>The campaign's entry: <paramref name="shown"/> with the changes laid over it. <paramref name="shown"/> itself when none of them says anything the book does not.</summary>
    public static ContentEntry Apply(ContentEntry book, ContentEntry shown, ChangedEntry? changed, bool creature)
    {
        var changes = changed == null ? [] : Compare(book, changed, creature).Select(v => v.Change).ToList();
        if (changes.Count == 0) return shown;

        var entry = Laid(book, shown, changes, creature);
        entry.Relaid = other => Apply(book, other, changed, creature);
        return entry;
    }

    /// <summary>
    /// A creature in play in the reader's language. Its sheet is a copy of the book's own words (<see cref="CreatureSheets.ToEntry"/>, <paramref name="own"/>), so whatever on it
    /// still says what the book says is shown as the translation has it, and the rest, which this creature has for itself, as it stands. <paramref name="own"/> itself where there is
    /// no translation, or no entry it was made from.
    /// </summary>
    /// <param name="blueprintId">The entry it was made from (<c>ActorDocument.BlueprintId</c>).</param>
    public static ContentEntry InLanguage(IContentRegistry registry, ContentEntry own, string? blueprintId, string? culture)
    {
        if (string.IsNullOrEmpty(blueprintId) || !registry.IsLocalized(culture)
            || registry.GetEntry(own.SystemId, own.Type, blueprintId[(blueprintId.LastIndexOf(':') + 1)..]) is not { } book) return own;
        var shown = registry.Localize(book, culture);
        if (ReferenceEquals(shown, book)) return own;

        var entry = Laid(book, shown, Between(book, book, own, creature: true, []), creature: true);
        entry.Name = own.Name;
        return entry;
    }

    private static ContentEntry Laid(ContentEntry book, ContentEntry shown, IReadOnlyList<EntryChange> changes, bool creature)
    {
        var plain = Ground(book, book, creature);
        var entry = Ground(book, shown, creature);
        foreach (var field in changes.GroupBy(c => c.Field, StringComparer.Ordinal))
        {
            var whole = field.LastOrDefault(c => c.Row == null);
            Set(entry, field.Key, whole != null ? whole.New() : ApplyRows(Rows(Get(plain, field.Key)) ?? [], Rows(Get(entry, field.Key)) ?? [], field));
        }

        return entry;
    }

    /// <summary>Each change beside the book of today. One the book says itself by now is left out: there is nothing to undo.</summary>
    public static IReadOnlyList<EntryChangeView> Compare(ContentEntry book, ChangedEntry changed, bool creature, ContentEntry? shown = null)
    {
        var plain = Ground(book, book, creature);
        var ground = shown == null ? plain : Ground(book, shown, creature);
        return changed.Changes.Select(c =>
            {
                var (now, read) = (Get(plain, c.Field), Get(ground, c.Field));
                if (c.Row != null)
                {
                    var (rows, translated) = (Rows(now) ?? [], Rows(read) ?? []);
                    var at = rows.FindIndex(r => NameOf(r) == c.Row);
                    now = at < 0 ? null : rows[at];
                    read = at >= 0 && translated.Count == rows.Count ? translated[at] : now;
                }

                return new EntryChangeView(c, now, read, !Same(now, c.Old()));
            })
            .Where(v => !Same(v.Book, v.Change.New()))
            .ToList();
    }

    /// <summary>
    /// The changes that turn the book's entry into <paramref name="edited"/>, which was edited in the language of <paramref name="shown"/>: what differs is judged there, and the
    /// book's value is kept as the book itself has it. A change that was there before keeps who made it, when, and on what.
    /// </summary>
    public static List<EntryChange> Between(ContentEntry book, ContentEntry shown, ContentEntry edited, bool creature, IReadOnlyList<EntryChange> before)
    {
        var plain = Ground(book, book, creature);
        var ground = Ground(book, shown, creature);
        var found = new List<EntryChange>();
        var keys = ground.Properties.Keys.Union(edited.Properties.Keys, StringComparer.Ordinal)
            .Where(k => k is not (ContentEntry.FlavorSourceKey or ContentEntry.TranslationSourceKey)).Append(Description).Append(Tags);
        foreach (var key in keys)
        {
            var (from, to) = (Get(ground, key), Get(edited, key));
            if (Same(from, to)) continue;
            found.AddRange(RowChanges(key, Rows(Get(plain, key)), Rows(from), Rows(to)) ?? [Change(key, null, Get(plain, key), to)]);
        }

        return found.Select(c => before.FirstOrDefault(b => b.Field == c.Field && Same(b.New(), c.New()) && (b.Row == c.Row || c.Now != null)) ?? c).ToList();
    }

    /// <summary>Two values as a comparison shows them: of two maps (what a spell rolls) only the keys that differ, anything else as it is.</summary>
    public static (object? Left, object? Right) Differing(object? left, object? right)
    {
        if (left is not IDictionary<string, object> a || right is not IDictionary<string, object> b) return (left, right);
        return (Only(a, b), Only(b, a));

        static Dictionary<string, object> Only(IDictionary<string, object> of, IDictionary<string, object> other) =>
            of.Where(p => !other.TryGetValue(p.Key, out var value) || !Same(p.Value, value)).ToDictionary(p => p.Key, p => p.Value);
    }

    /// <summary>The change made on what the book says today: the GM keeps it, having seen the book's new value.</summary>
    public static EntryChange OnBookOfToday(EntryChangeView view) =>
        new() { Field = view.Change.Field, Row = view.Change.Row, Was = Write(view.Book), Now = view.Change.Now, By = view.Change.By, At = view.Change.At };

    public static bool SameChanges(IReadOnlyList<EntryChange> left, IReadOnlyList<EntryChange> right) =>
        left.Select(c => (c.Field, c.Row, c.Was, c.Now)).SequenceEqual(right.Select(c => (c.Field, c.Row, c.Was, c.Now)));

    private static EntryChange Change(string field, string? row, object? was, object? now) => new() { Field = field, Row = row, Was = Write(was), Now = Write(now) };

    /// <summary>The changes row by row; null when the rows cannot be told apart by name, or were put in another order, and the list counts as one change.</summary>
    private static List<EntryChange>? RowChanges(string field, List<IDictionary<string, object>>? plain, List<IDictionary<string, object>>? from, List<IDictionary<string, object>>? to)
    {
        if (plain == null || from == null || to == null || plain.Count != from.Count || !Named(plain) || !Named(from) || !Named(to)) return null;
        var found = new List<EntryChange>();
        var known = from.Select(NameOf).ToHashSet();
        var taken = new HashSet<string?>();
        for (var i = 0; i < from.Count; i++)
        {
            var row = to.FirstOrDefault(r => NameOf(r) == NameOf(from[i]));
            // Renamed in place.
            if (row == null && to.Count == from.Count && !known.Contains(NameOf(to[i]))) row = to[i];
            if (row != null) taken.Add(NameOf(row));
            if (row == null || !Same(from[i], row)) found.Add(Change(field, NameOf(plain[i]), plain[i], row));
        }

        found.AddRange(to.Where(r => !taken.Contains(NameOf(r))).Select(r => Change(field, NameOf(r), null, r)));
        return Same(ApplyRows(plain, from, found), to) ? found : null;
    }

    private static List<object> ApplyRows(List<IDictionary<string, object>> plain, List<IDictionary<string, object>> shown, IEnumerable<EntryChange> changes)
    {
        // A translation with another number of rows cannot be matched to the book's: the book's own rows are changed.
        var rows = (shown.Count == plain.Count ? shown : plain).Select(r => (object?)r).ToList();
        foreach (var change in changes)
        {
            var at = plain.FindIndex(r => NameOf(r) == change.Row);
            if (at >= 0) rows[at] = change.New();
            else if (change.New() is { } row) rows.Add(row);
        }

        return rows.OfType<object>().ToList();
    }

    private static object? Get(ContentEntry entry, string field) => field switch
    {
        Description => entry.Description,
        Tags => entry.Tags.Cast<object>().ToList(),
        _ => entry.Properties.GetValueOrDefault(field)
    };

    private static void Set(ContentEntry entry, string field, object? value)
    {
        if (field == Description) entry.Description = value?.ToString();
        else if (field == Tags) entry.Tags = (value as IEnumerable<object> ?? []).Select(t => t.ToString()!).ToList();
        else if (value == null) entry.Properties.Remove(field);
        else entry.Properties[field] = value;
    }

    private static string? NameOf(IDictionary<string, object> row) => row.TryGetValue("name", out var name) && name?.ToString() is { Length: > 0 } text ? text : null;

    private static bool Named(List<IDictionary<string, object>> rows) => rows.All(r => NameOf(r) != null) && rows.Select(NameOf).Distinct(StringComparer.Ordinal).Count() == rows.Count;

    /// <summary>The rows of a list; an empty or absent one has none. Null when the value is no list of rows.</summary>
    private static List<IDictionary<string, object>>? Rows(object? value) => value switch
    {
        null => [],
        string => null,
        IEnumerable<object> list when list.All(i => i is IDictionary<string, object>) => list.Cast<IDictionary<string, object>>().ToList(),
        _ => null
    };

    /// <summary>Equal to a reader: a form writes an empty text or list where the book has nothing, and that is no change.</summary>
    internal static bool Same(object? left, object? right) => YamlValues.SameValue(Trimmed(left), Trimmed(right));

    private static bool IsEmpty(object? value) => Trimmed(value) == null;

    private static object? Trimmed(object? value)
    {
        switch (value)
        {
            case null:
                return null;
            case string text:
                return string.IsNullOrWhiteSpace(text) ? null : text.ReplaceLineEndings("\n").TrimEnd();
            case IDictionary<string, object> map:
                var kept = map.Select(p => (p.Key, Value: Trimmed(p.Value))).Where(p => p.Value != null).ToDictionary(p => p.Key, p => p.Value!);
                return kept.Count == 0 ? null : kept;
            case System.Collections.IEnumerable list:
                var items = list.Cast<object?>().Select(Trimmed).Where(i => i != null).ToList();
                return items.Count == 0 ? null : items;
            default:
                return value;
        }
    }

    /// <summary>What a file may bring into <paramref name="campaignId"/>: each entry once, each with something changed.</summary>
    public static EntryChangesDocument Sanitized(EntryChangesDocument document, string campaignId) => new()
    {
        Id = EntryChangesDocument.IdFor(campaignId),
        CampaignId = campaignId,
        Entries = document.Entries.Where(e => !string.IsNullOrWhiteSpace(e?.Type) && !string.IsNullOrWhiteSpace(e.EntryId) && e.Changes is { Count: > 0 })
            .DistinctBy(e => (e.Type.ToLowerInvariant(), e.EntryId)).ToList()
    };

    /// <summary>
    /// Whether entries of this type can be changed in a campaign: creatures, spells and items. Classes, feats and other entries that carry features and scripts, conditions and
    /// hazards are not (docs/ENTRY_CHANGES_DESIGN.md, "Later").
    /// </summary>
    public static bool CanChange(SystemDefinition? system, string type)
    {
        if (system?.EntityTypes.FirstOrDefault(t => string.Equals(t.Type, type, StringComparison.OrdinalIgnoreCase)) is not { } found || found.Hazard != null || found.CampaignConditions) return false;
        return found.ActorBlueprint
            || system.SheetRules?.Inventory?.Types.Contains(type, StringComparer.OrdinalIgnoreCase) == true
            || found.Type.ToLowerInvariant() is "spell" or "item" or "trinket" or "rune";
    }

    public static bool IsCreature(SystemDefinition? system, string type) =>
        system?.EntityTypes.Any(t => t.ActorBlueprint && string.Equals(t.Type, type, StringComparison.OrdinalIgnoreCase)) == true;
}
