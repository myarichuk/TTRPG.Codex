using Codex.Plugin.Abstractions;

namespace Codex.Web.Components.Shared;

/// <summary>A Collection field whose rows are numbers by level (a class's spell slots, its feat picks): its <c>columns</c> have a <c>level</c> and only
/// numbers and short texts beside it. The form and the Library draw it as a table.</summary>
public static class LevelTable
{
    public const string LevelKey = "level";

    public static bool Is(FieldDefinition? field) =>
        field is { Type: FieldType.Collection, Columns: { Count: > 1 } columns } && columns.Any(c => c.Key == LevelKey) && columns.All(c => c.Type is FieldType.Number or FieldType.Text);

    /// <summary>The level a new row is for: one above the highest written, or null at the top of the table.</summary>
    public static long? Next(IEnumerable<Dictionary<string, object>> rows, FieldDefinition field)
    {
        var next = rows.Select(r => long.TryParse(r.GetValueOrDefault(LevelKey)?.ToString(), out var level) ? level : 0).DefaultIfEmpty(0).Max() + 1;
        return next > (field.Columns!.First(c => c.Key == LevelKey).Max ?? double.MaxValue) ? null : next;
    }
}
