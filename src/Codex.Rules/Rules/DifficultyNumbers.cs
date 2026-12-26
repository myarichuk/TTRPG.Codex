using System.Globalization;
using Codex.Plugin.Abstractions;

namespace Codex.Rules;

/// <summary>
/// The numbers of a system's difficulty readout one by one, so a campaign can hold its own for some of them (<c>CampaignDocument.DifficultyNumbers</c>). A number is named by a
/// key: <c>budget/3/low</c> (shape <c>sum</c>: level 3's budget for the band), and for <c>byLevel</c> <c>worth/-2</c> (a creature two levels below the party),
/// <c>band/low</c> and <c>band/low/each</c> (its budget, and what each character more or fewer adds or takes). Only the numbers that differ from the system's are kept, so the
/// others follow the system when it changes, and a key the system no longer has is passed over.
/// </summary>
public static class DifficultyNumbers
{
    /// <summary>The most a number may be; far above any book's, and small enough that no total overflows.</summary>
    public const int Most = 1_000_000;

    public static string BudgetKey(string level, string band) => $"budget/{level}/{band}";
    public static string WorthKey(int delta) => string.Create(CultureInfo.InvariantCulture, $"worth/{delta}");
    public static string BandKey(string band) => $"band/{band}";
    public static string EachKey(string band) => $"band/{band}/each";

    /// <summary>Every number of the rules by its key.</summary>
    public static Dictionary<string, int> Of(DifficultyRules rules)
    {
        var numbers = new Dictionary<string, int>(StringComparer.Ordinal);
        if (rules.Shape == DifficultyRules.ShapeSum)
        {
            foreach (var row in rules.Budget)
            {
                foreach (var band in rules.Bands) numbers[BudgetKey(row["level"], band.Key)] = int.Parse(row[band.Key], CultureInfo.InvariantCulture);
            }

            return numbers;
        }

        foreach (var value in rules.Values) numbers[WorthKey(value.Delta ?? 0)] = value.Value ?? 0;
        foreach (var band in rules.Bands)
        {
            numbers[BandKey(band.Key)] = band.Value ?? 0;
            numbers[EachKey(band.Key)] = band.PerCharacter ?? 0;
        }

        return numbers;
    }

    /// <summary>The ones of <paramref name="numbers"/> that differ from the system's: what a campaign stores.</summary>
    public static Dictionary<string, int> Changed(DifficultyRules rules, IReadOnlyDictionary<string, int> numbers) =>
        Of(rules).Where(n => numbers.TryGetValue(n.Key, out var own) && own != n.Value).ToDictionary(n => n.Key, n => numbers[n.Key], StringComparer.Ordinal);

    /// <summary>The rules with the campaign's own numbers in place of the system's. The rules themselves when the campaign has none; otherwise a copy, since a system's rules are shared by every campaign.</summary>
    public static DifficultyRules With(DifficultyRules rules, IReadOnlyDictionary<string, int> own)
    {
        if (own.Count == 0 || Changed(rules, own).Count == 0) return rules;
        int Number(string key, int system) => own.TryGetValue(key, out var number) ? Math.Clamp(number, 0, Most) : system;
        var copy = rules.Copy();
        copy.Budget = rules.Budget.Select(row => row.ToDictionary(c => c.Key,
            c => c.Key == "level" ? c.Value : Number(BudgetKey(row["level"], c.Key), int.Parse(c.Value, CultureInfo.InvariantCulture)).ToString(CultureInfo.InvariantCulture))).ToList();
        copy.Values = rules.Values.Select(v => new DifficultyValue { Delta = v.Delta, Value = Number(WorthKey(v.Delta ?? 0), v.Value ?? 0) }).ToList();
        if (rules.Shape == DifficultyRules.ShapeByLevel)
        {
            copy.Bands = rules.Bands.Select(b =>
            {
                var band = b.Copy();
                band.Value = Number(BandKey(b.Key), b.Value ?? 0);
                band.PerCharacter = Number(EachKey(b.Key), b.PerCharacter ?? 0);
                return band;
            }).ToList();
        }

        return copy;
    }

    /// <summary>The first place where a band's budget is smaller than the band before it, with the key of the number to look at; null when they are in order. Under
    /// <c>byLevel</c> only the party size the budgets are written for is looked at: the loader asks a system's author for more, and for any other size the rating keeps the bands in order itself.</summary>
    public static (string Key, DifficultyIssue Issue)? Crossing(DifficultyRules rules)
    {
        for (var i = 1; i < rules.Bands.Count; i++)
        {
            var (before, band) = (rules.Bands[i - 1], rules.Bands[i]);
            if (rules.Shape == DifficultyRules.ShapeSum)
            {
                foreach (var row in rules.Budget.Where(r => int.Parse(r[band.Key], CultureInfo.InvariantCulture) < int.Parse(r[before.Key], CultureInfo.InvariantCulture)))
                {
                    return (BudgetKey(row["level"], band.Key), new DifficultyIssue("Encounters.Numbers.CrossLevel", band.Label, before.Label, row["level"]));
                }

                continue;
            }

            if ((band.Value ?? 0) < (before.Value ?? 0)) return (BandKey(band.Key), new DifficultyIssue("Encounters.Numbers.Cross", band.Label, before.Label));
        }

        return null;
    }
}
