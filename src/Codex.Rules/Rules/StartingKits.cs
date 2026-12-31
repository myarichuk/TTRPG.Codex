using System.Globalization;
using System.Text.RegularExpressions;
using Codex.Plugin.Abstractions;

namespace Codex.Rules;

/// <summary>One lettered option of a starting kit: the Library's items it names, its coins by sheet field, and whether it names more than those (an instrument of your choice).</summary>
public sealed record StartingKit(ContentEntry Source, string Letter, IReadOnlyList<(ContentEntry Item, int Quantity)> Items, IReadOnlyList<(string Field, int Count)> Coins, bool HasMore);

/// <summary>
/// Reads the starting gear an entry prints as text (<c>(a) Chain Mail, 8 Javelins, and 4 GP; or (b) 155 GP</c>) into items of the Library, so a player can take
/// a kit with one press (<see cref="InventoryRules.Kits"/>). Only a name that matches an item is read; anything else is left to the text, never guessed.
/// </summary>
public static partial class StartingKits
{
    /// <summary>The options of <paramref name="source"/>'s text that name at least one item of the Library or some coins, lettered in the order they are printed.</summary>
    /// <param name="coins">The sheet fields that keep coins (<see cref="InventoryRules.Coins"/>), named as the text names them: <c>gp</c> reads "4 GP". None: coins stay in the text.</param>
    public static IReadOnlyList<StartingKit> Read(ContentEntry source, string property, IEnumerable<ContentEntry> items, IReadOnlyCollection<string>? coins = null)
    {
        if (source.Properties.GetValueOrDefault(property)?.ToString() is not { Length: > 0 } text) return Array.Empty<StartingKit>();
        var marks = OptionMark().Matches(text);
        if (marks.Count == 0) return Array.Empty<StartingKit>();

        var byName = new Dictionary<string, ContentEntry>(StringComparer.Ordinal);
        foreach (var item in items) byName.TryAdd(Words(item.Name), item);

        var kits = new List<StartingKit>();
        for (var i = 0; i < marks.Count; i++)
        {
            var start = marks[i].Index + marks[i].Length;
            var option = text[start..(i + 1 < marks.Count ? marks[i + 1].Index : text.Length)];
            var found = new List<(ContentEntry, int)>();
            var purse = new List<(string, int)>();
            var more = false;
            foreach (var part in Separator().Split(option).Select(p => p.Trim(' ', ';', '.')).Where(p => p.Length > 0 && p != "or"))
            {
                if (coins != null && CoinPart().Match(part) is { Success: true } money && coins.FirstOrDefault(c => c.Equals(money.Groups["coin"].Value, StringComparison.OrdinalIgnoreCase)) is { } field)
                {
                    purse.Add((field, Number(money.Groups["count"].Value.Replace(",", ""))));
                }
                else if (Find(part, byName) is { } item) found.Add(item);
                else more = true;
            }

            // The letter is the option's place: a pack may print two (a)s.
            if (found.Count > 0 || purse.Count > 0) kits.Add(new StartingKit(source, ((char)('A' + i)).ToString(), found, purse, more));
        }

        return kits;
    }

    // "8 Javelins", "Book (history)", "Parchment (8 sheets)", "Arcane Focus (crystal)": the name as it is, in the singular, or the item in brackets.
    private static (ContentEntry, int)? Find(string part, Dictionary<string, ContentEntry> byName)
    {
        var match = Part().Match(part);
        if (!match.Success) return null;
        var inside = match.Groups["inside"].Value;
        var quantity = match.Groups["count"].Success ? Number(match.Groups["count"].Value) : LeadingNumber().Match(inside) is { Success: true } sheets ? Number(sheets.Value) : 1;
        var name = match.Groups["name"].Value;
        foreach (var candidate in new[] { name, Trimmed(name, "s"), Trimmed(name, "es"), inside })
        {
            if (candidate.Length > 0 && byName.TryGetValue(Words(candidate), out var item)) return (item, Math.Max(1, quantity));
        }

        return null;
    }

    private static int Number(string text) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : 1;

    private static string Trimmed(string name, string ending) => name.EndsWith(ending, StringComparison.OrdinalIgnoreCase) ? name[..^ending.Length] : string.Empty;

    // The words in any order and with either apostrophe: "Traveler's Clothes" is the Library's "Clothes, Traveler's".
    private static string Words(string name) =>
        string.Join(' ', name.Replace('\u2019', '\'').ToLowerInvariant().Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries).Order(StringComparer.Ordinal));

    [GeneratedRegex(@"\([a-hA-H]\)")]
    private static partial Regex OptionMark();

    [GeneratedRegex(@"^(?<count>[\d,]+)\s*(?<coin>[A-Za-z]+)$")]
    private static partial Regex CoinPart();

    // Commas and "and" outside brackets.
    [GeneratedRegex(@"(?:,\s*(?:and\s+)?|\s+and\s+|;\s*|\s+or\s*$)(?![^()]*\))")]
    private static partial Regex Separator();

    [GeneratedRegex(@"^(?:(?<count>\d+)\s+)?(?<name>[^()]+?)\s*(?:\((?<inside>[^()]*)\))?$")]
    private static partial Regex Part();

    [GeneratedRegex(@"^\d+")]
    private static partial Regex LeadingNumber();
}
