using System.Globalization;
using System.Text.RegularExpressions;
using Codex.Localization;
using Codex.Plugin.Abstractions;
using Codex.Plugin.Abstractions.Dice;

namespace Codex.Web.Components.Shared;

/// <summary>A dice expression in the reader's words: the kinds of damage it names (<c>1d12[electricity]+1d4[sonic]</c>) as the system calls them.</summary>
public static partial class DiceWords
{
    /// <summary>One that names no kind is returned as it is, but for the least a die counts for. In Hebrew each die stands apart, so the words between them do not reorder it.</summary>
    public static string Say(SystemDefinition? system, string expression) => Kinds(system, Least().Replace(expression, " (≥$1)"));

    private static string Kinds(SystemDefinition? system, string expression) =>
        !expression.Contains('[') ? expression
            // A page that reads the direction off the first letter would take it from the "d" of a die: the mark in front says it instead.
            : (SupportedCultures.IsRtl(CultureInfo.CurrentUICulture) ? "\u200F" : string.Empty)
                + Die().Replace(DiceExpressionParser.Say(expression, word => system?.DisplayValue(word) ?? word), m => Bidi.Ltr(m.Value));

    // Dice that count for no less than a number: 2d6min3 reads 2d6 (≥3).
    [GeneratedRegex(@"(?<=[0-9])min([0-9]+)")]
    private static partial Regex Least();

    [GeneratedRegex(@"[0-9]*d[0-9]+(?![\p{L}])")]
    private static partial Regex Die();
}
