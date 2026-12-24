using System.Globalization;
using System.Text.RegularExpressions;

namespace Codex.ContentImport.Degrees;

/// <summary>What the sheet rolls for a spell (the <c>use</c> map of its entry), or why nothing is written for a spell whose text prints dice.</summary>
/// <param name="Use">The map as YAML, or null.</param>
/// <param name="LeftOut">Our own words for why there is none; null when there is a map or the text has no dice.</param>
public sealed record SpellRoll(string? Use, string? LeftOut);

/// <summary>
/// Reads the damage or healing of a spell, and what a higher rank adds, from the spell's own text, by a few fixed sentence shapes. A number the sheet rolls has to be right, so a text that does not fit is left as
/// text: a spell with two kinds of damage, one whose dice are for later (an aura, a weapon it strengthens, a battle form), and one whose "Heightened" line this does not understand all get no dice,
/// never the dice without their heightening. Persistent damage is not part of the roll: it is written beside it (<c>lasting</c>), with the outcomes that give another part of it than usual.
/// </summary>
public static class SpellRolls
{
    private const string Dice = @"\d+d\d+(?:\+\d+)?";
    private const string Types = "acid|bludgeoning|cold|electricity|fire|force|mental|piercing|poison|slashing|sonic|spirit|vitality|void";
    private const RegexOptions Options = RegexOptions.CultureInvariant | RegexOptions.Compiled;

    /// <summary>The name of the other version of a healing spell, as the system's translations know it.</summary>
    public const string TwoActions = "2 actions", ThreeActions = "3 actions";

    private static readonly Regex AnyDice = new(@"\d+d\d+", Options);
    private static readonly Regex Label = new(@"\n\s*\*\*(?<label>Critical Success|Success|Failure|Critical Failure|Heightened \((?<rank>[^)]*)\))\.\*\*", Options);

    // "6d6 fire damage", "12d10 damage", "2d6 bludgeoning, piercing, or slashing damage"; the word before "damage" may be one we do not know ("energy"), but never "persistent".
    private static readonly Regex Damage = new($@"(?<dice>{Dice}) (?:(?<type>{Types}) |(?:{Types})(?:, (?:{Types}))*,? or (?:{Types}) |(?<other>(?!persistent)[a-z]+) )?damage\b", Options);
    private static readonly Regex Healing = new($@"(?:restor|regain)[^.]*?(?<dice>{Dice}) Hit Points\b", Options);

    // "The damage increases by 2d6", "The initial damage increases by 1d4", "The amount of healing or damage increases by 1d8", "Increase the damage by 2d6".
    private static readonly Regex Increase = new($@"(?<!persistent )(?<!persistent (?:{Types}) )\b(?:damage|healing) increases by (?<dice>{Dice})|\bIncrease the (?:damage|healing) by (?<dice>{Dice})", Options);
    private static readonly Regex OnlyPersistent = new($@"^The persistent (?:(?:{Types}) )?damage increases by [^.,]*\.$", Options);
    private static readonly Regex Persistent = new($@"(?<dice>\d+(?:d\d+)?) persistent (?<type>bleed|{Types}) damage\b", Options);
    private static readonly Regex MorePersistent = new($@"\bpersistent (?:(?:bleed|{Types}) )?damage (?:on a critical (?:failure|hit) )?(?:increases )?by (?<dice>\d+(?:d\d+)?)", Options);
    private static readonly Regex MoreNumbers = new(@"\d+d\d+|\bdamage\b|\bheal|Hit Point|\badditional\b|-action", Options | RegexOptions.IgnoreCase);

    // A basic save by name, or by its degrees: half on a success and double on a critical failure. Any other set of results is only in the text.
    private static readonly Regex BasicSave = new(@"\bbasic (?:Fortitude|Reflex|Will)\b", Options);
    private static readonly Regex HalfDamage = new($@"\btakes half (?:the )?(?:(?:{Types}) )?damage\b", Options);
    private static readonly Regex DoubleDamage = new($@"\btakes double (?:(?:{Types}) |initial and persistent )?damage\b", Options);

    private static readonly Regex TwoActionHealing = new(@"\[2 actions\][^\[]*?(?:increase the Hit Points restored by (?<more>\d+)|restores an additional (?<more>\d+) Hit Points)", Options);
    private static readonly Regex TwoActionStep = new(@"(?:extra|additional) healing for the 2-action version increases by (?<more>\d+)", Options);
    private static readonly Regex MissilePerAction = new(@"For each additional action [^.]*? by one, to a maximum of three \w+ for 3 actions\.", Options);
    private static readonly Regex MissileStep = new(@"^You \w+ one additional \w+ with each action you spend\.$", Options);

    public static SpellRoll Read(string? kind, IReadOnlyCollection<string> traits, string? defense, string description)
    {
        if (kind is not ("spell" or "cantrip" or "focus") || !AnyDice.IsMatch(description)) return new SpellRoll(null, null);
        if (traits.Contains("polymorph")) return new SpellRoll(null, "a battle form");

        var labels = Label.Matches(description);
        var body = labels.Count == 0 ? description : description[..labels[0].Index];
        string Part(int i) => description[(labels[i].Index + labels[i].Length)..(i + 1 < labels.Count ? labels[i + 1].Index : description.Length)].Trim();
        var degree = Regex.IsMatch(defense ?? string.Empty, @"\bAC\b") ? "Success" : "Failure";

        // The dice stand in the text, or, in a few spells, in the degree that is neither doubled nor halved.
        var source = body;
        var damage = Damage.Matches(source);
        var healing = Healing.Matches(source);
        if (damage.Count == 0 && healing.Count == 0)
        {
            source = Enumerable.Range(0, labels.Count).Where(i => labels[i].Groups["label"].Value == degree).Select(Part).FirstOrDefault() ?? string.Empty;
            damage = Damage.Matches(source);
        }

        var heals = healing.Count > 0 && (damage.Count == 0 || healing[0].Index < damage[0].Index);
        if (!heals && damage.Count == 0) return new SpellRoll(null, "no damage or healing of its own");
        if (heals ? healing.Count > 1 || damage.Count > 0 : damage.Count > 1 && !Choice(source, damage)) return new SpellRoll(null, "more than one amount");

        // Dice with nothing to roll them against are for later: what an aura, a wall or a strengthened weapon does.
        var missiles = MissilePerAction.IsMatch(body);
        var versions = body.Contains("\n[1 action]", StringComparison.Ordinal);
        if (!heals && string.IsNullOrEmpty(defense) && !versions && !body.Contains("automatically hits", StringComparison.Ordinal)) return new SpellRoll(null, "not dealt by casting it");

        var dice = (heals ? healing : damage)[0].Groups["dice"].Value;
        var type = heals || damage.Count > 1 || !damage[0].Groups["type"].Success ? null : damage[0].Groups["type"].Value;
        string? perRank = null, step = null, twoActionStep = null;
        for (var i = 0; i < labels.Count; i++)
        {
            if (!labels[i].Groups["rank"].Success) continue;
            var text = Part(i);
            var twoActions = TwoActionStep.Match(text);
            if (!labels[i].Groups["rank"].Value.StartsWith('+'))
            {
                if (MoreNumbers.IsMatch(text)) return new SpellRoll(null, "another amount at a fixed rank");
                continue;
            }

            if (missiles && MissileStep.IsMatch(text)) perRank = dice;
            else if (Increase.Match(text) is { Success: true } more && (twoActions.Success || !text.Contains("-action", StringComparison.Ordinal))) perRank = more.Groups["dice"].Value;
            else if (!OnlyPersistent.IsMatch(FirstClause(text)) && MoreNumbers.IsMatch(text)) return new SpellRoll(null, "a heightened line in other words");
            if (twoActions.Success) twoActionStep = twoActions.Groups["more"].Value;
            step = labels[i].Groups["rank"].Value[1..];
        }

        var parts = new List<string> { $"damage: {dice}" };
        if (type != null) parts.Add($"damageType: {type}");
        if (heals) parts.Add("heals: true");
        string Degree(string label) => Enumerable.Range(0, labels.Count).Where(i => labels[i].Groups["label"].Value == label).Select(Part).FirstOrDefault() ?? string.Empty;
        if (!heals && (BasicSave.IsMatch(defense ?? string.Empty) || BasicSave.IsMatch(body) || (HalfDamage.IsMatch(Degree("Success")) && DoubleDamage.IsMatch(Degree("Critical Failure"))))) parts.Add("onSave: half");
        if (perRank != null) parts.Add($"perSlot: {perRank}");
        if (perRank != null && step != "1") parts.Add($"slotStep: {step}");
        if (missiles)
        {
            if (perRank == null) return new SpellRoll(null, "a heightened line in other words");
            var each = $"{{ {TwoActions}: {Times(dice, 2)}, {ThreeActions}: {Times(dice, 3)} }}";
            parts.Add($"alternatives: {each}");
            parts.Add($"alternativesPerSlot: {each}");
        }
        else if (heals && TwoActionHealing.Match(body) is { Success: true } two)
        {
            if (perRank == null || twoActionStep == null) return new SpellRoll(null, "a heightened line in other words");
            parts.Add($"alternatives: {{ {TwoActions}: {dice}+{two.Groups["more"].Value} }}");
            parts.Add($"alternativesPerSlot: {{ {TwoActions}: {perRank}+{twoActionStep} }}");
        }

        if (!heals && Lasting(body, Degree, labels.Where(l => l.Groups["rank"].Success).Select(l => (l.Groups["rank"].Value, Part(labels.ToList().IndexOf(l)))).ToList()) is { } lasting) parts.Add($"lasting: {lasting}");
        return new SpellRoll("{ " + string.Join(", ", parts) + " }", null);
    }

    /// <summary>The persistent damage a spell leaves (<c>use.lasting</c>). A target that saves takes none, one that fails takes it and one that fails critically takes it twice, as the sheet
    /// does by itself; <c>on</c> says where the text says something else. Null when the text prints none, or several, or heightens it in words this does not know.</summary>
    private static string? Lasting(string body, Func<string, string> degree, IReadOnlyList<(string Rank, string Text)> heightened)
    {
        var (onHit, onFailure) = (degree("Critical Success"), degree("Critical Failure"));
        var printed = new[] { body, onHit, onFailure }.SelectMany((text, at) => Persistent.Matches(text).Select(m => (Match: m, At: at, Text: text))).ToList();
        if (printed.Count != 1) return null;
        var (found, place, source) = printed[0];
        var sentence = source[(source.LastIndexOf(". ", found.Index, StringComparison.Ordinal) + 1)..found.Index];
        var on = place == 1 ? "{ hit: 0, criticalHit: 1 }"
            : place == 2 || sentence.Contains("on a critical failure", StringComparison.Ordinal) ? "{ failure: 0, criticalFailure: 1 }"
            : onFailure.Contains("full persistent damage", StringComparison.Ordinal) || (onFailure.StartsWith("As failure", StringComparison.Ordinal) && !onFailure.Contains("double", StringComparison.Ordinal)) ? "{ criticalFailure: 1 }"
            : null;
        var parts = new List<string> { $"damage: {found.Groups["dice"].Value}", $"type: {found.Groups["type"].Value}" };
        foreach (var (rank, text) in heightened.Where(h => h.Text.Contains("persistent", StringComparison.Ordinal)))
        {
            if (!rank.StartsWith('+') || MorePersistent.Match(text) is not { Success: true } more) return null;
            parts.Add($"perSlot: {more.Groups["dice"].Value}");
            if (rank != "+1") parts.Add($"slotStep: {rank[1..]}");
        }

        if (on != null) parts.Add($"on: {on}");
        return "{ " + string.Join(", ", parts) + " }";
    }

    // "your choice of 2d6 slashing damage or 2d6 piercing damage": one amount, of a type the caster picks.
    private static bool Choice(string source, MatchCollection damage) =>
        damage.Count == 2 && damage[0].Groups["dice"].Value == damage[1].Groups["dice"].Value && source[(damage[0].Index + damage[0].Length)..damage[1].Index] == " or ";

    // "The persistent poison damage increases by 1d6 and snake HP increases by 6." says nothing of the first damage.
    private static string FirstClause(string text) => Regex.Replace(text, @" and \w+ HP increases by \d+\.$", ".");

    private static string Times(string dice, int times)
    {
        var parts = Regex.Match(dice, @"^(\d+)d(\d+)(?:\+(\d+))?$");
        int Number(int group) => int.Parse(parts.Groups[group].Value, CultureInfo.InvariantCulture) * times;
        return $"{Number(1)}d{parts.Groups[2].Value}{(parts.Groups[3].Success ? "+" + Number(3) : string.Empty)}";
    }
}
