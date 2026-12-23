using System.Globalization;
using System.Text.RegularExpressions;
using Codex.Plugin.Abstractions;
using Codex.Rules.Systems;

namespace Codex.Rules;

/// <summary>One thing wrong with a campaign condition's entry (docs/CAMPAIGN_CONDITIONS_DESIGN.md, 5.1): a resource <see cref="Key"/> and its <see cref="Args"/>,
/// so a form or the world builder can say it in the reader's language, and <see cref="English"/> for logs. <see cref="Path"/> is where in the entry it is
/// (<c>name</c>, <c>modifiers[0]</c>, <c>ends</c>, <c>value.max</c>; a modifier's index is its place in what was written); empty for the entry as a whole. The same shape as
/// <see cref="SheetConditions.UnreachedKindModifiers"/>: the key is a resource key (<c>Wizard.Condition.*</c>) and a test holds the English to the key's text once the strings exist.</summary>
public sealed record CampaignConditionProblem(string EntryId, string Name, string Path, string Key, IReadOnlyList<object?> Args)
{
    /// <summary>The problem in English, with no path: the text the resource string has.</summary>
    public string English => CampaignConditionProblems.English(Key, Args);

    /// <summary>The problem in the reader's language, through <paramref name="say"/> (resource key and arguments in, text out); English without one.</summary>
    public string Text(Func<string, object?[], string>? say = null) => say != null ? say(Key, Args.ToArray()) : English;

    /// <summary>The problem with its path in front (<c>modifiers[0]: ...</c>), for a log.</summary>
    public override string ToString() => Path.Length == 0 ? English : $"{Path}: {English}";
}

/// <summary>The resource keys of <see cref="CampaignConditionProblem"/> and their English text (<c>{0}</c> and on are the arguments, in order).</summary>
public static class CampaignConditionProblems
{
    public const string NameEmpty = "Wizard.Condition.NameEmpty";
    public const string NameTooLong = "Wizard.Condition.NameTooLong";
    public const string NameMarker = "Wizard.Condition.NameMarker";
    public const string ImpliesEmpty = "Wizard.Condition.ImpliesEmpty";
    public const string NameClashBook = "Wizard.Condition.NameClashBook";
    public const string NameClashVitals = "Wizard.Condition.NameClashVitals";
    public const string NameClashTranslation = "Wizard.Condition.NameClashTranslation";
    public const string NameClashCampaign = "Wizard.Condition.NameClashCampaign";
    public const string IdEmpty = "Wizard.Condition.IdEmpty";
    public const string IdTaken = "Wizard.Condition.IdTaken";
    public const string ModifierShape = "Wizard.Condition.ModifierShape";
    public const string ModifierKey = "Wizard.Condition.ModifierKey";
    public const string TargetEmpty = "Wizard.Condition.TargetEmpty";
    public const string TargetUnknown = "Wizard.Condition.TargetUnknown";
    public const string AmountEmpty = "Wizard.Condition.AmountEmpty";
    public const string AmountUnreadable = "Wizard.Condition.AmountUnreadable";
    public const string AmountValueUnvalued = "Wizard.Condition.AmountValueUnvalued";
    public const string AmountDiceUnread = "Wizard.Condition.AmountDiceUnread";
    public const string AmountEdgeUnread = "Wizard.Condition.AmountEdgeUnread";
    public const string TypeUnknown = "Wizard.Condition.TypeUnknown";
    public const string EndsShape = "Wizard.Condition.EndsShape";
    public const string EndsDate = "Wizard.Condition.EndsDate";
    public const string EndsKind = "Wizard.Condition.EndsKind";
    public const string EndsRounds = "Wizard.Condition.EndsRounds";
    public const string EndsTimes = "Wizard.Condition.EndsTimes";
    public const string EndsTimesMoment = "Wizard.Condition.EndsTimesMoment";
    public const string EndsTurn = "Wizard.Condition.EndsTurn";
    public const string EndsTurnMoment = "Wizard.Condition.EndsTurnMoment";
    public const string EndsMoment = "Wizard.Condition.EndsMoment";
    public const string EndsOnValued = "Wizard.Condition.EndsOnValued";
    public const string ValueShape = "Wizard.Condition.ValueShape";
    public const string ValueKeyWritten = "Wizard.Condition.ValueKeyWritten";
    public const string ImpliesShape = "Wizard.Condition.ImpliesShape";
    public const string ImpliesCampaign = "Wizard.Condition.ImpliesCampaign";
    public const string ImpliesUnknown = "Wizard.Condition.ImpliesUnknown";
    public const string ImpliesValue = "Wizard.Condition.ImpliesValue";
    public const string TooManyModifiers = "Wizard.Condition.TooManyModifiers";
    public const string TooManyImplies = "Wizard.Condition.TooManyImplies";

    // The loader's own condition checks (ConditionEffectChecks, ImplicationChecks), each with a key of its own and its arguments apart. The loader's English text is unchanged (a
    // test pins it); CampaignConditions.Check reads each message's wording back into one of these (LoaderProblem) so the form says it in the reader's language.
    public const string LoaderDicePool = "Wizard.Condition.Loader.DicePool";
    public const string LoaderKeyClash = "Wizard.Condition.Loader.KeyClash";
    public const string LoaderKeyShared = "Wizard.Condition.Loader.KeyShared";
    public const string LoaderKeyExhaustion = "Wizard.Condition.Loader.KeyExhaustion";
    public const string LoaderMaxUnreadable = "Wizard.Condition.Loader.MaxUnreadable";
    public const string LoaderDecreaseOn = "Wizard.Condition.Loader.DecreaseOn";
    public const string LoaderDecreaseBy = "Wizard.Condition.Loader.DecreaseBy";
    public const string LoaderRouting = "Wizard.Condition.Loader.Routing";
    public const string LoaderImpliesTwice = "Wizard.Condition.Loader.ImpliesTwice";
    public const string LoaderStaysUnderValued = "Wizard.Condition.Loader.StaysUnderValued";
    public const string LoaderStaysOnValued = "Wizard.Condition.Loader.StaysOnValued";
    public const string LoaderAboveMax = "Wizard.Condition.Loader.AboveMax";
    public const string LoaderValueUnreadable = "Wizard.Condition.Loader.ValueUnreadable";

    /// <summary>A problem of the loader's own condition checks that has no key of its own (one a campaign condition's form cannot reach, or wording this reader does not know):
    /// <c>{0}</c> is the loader's text, unchanged, so it is shown in English.</summary>
    public const string Loader = "Wizard.Condition.Loader";

    /// <summary>The English text of each key, as a format string over the arguments.</summary>
    public static readonly IReadOnlyDictionary<string, string> Formats = new Dictionary<string, string>
    {
        [NameEmpty] = "A condition needs a name.",
        [NameTooLong] = "The name '{0}' is longer than {1} characters.",
        [NameMarker] = "A condition's name is one line of plain text: it cannot have a line that starts with ':::'.",
        [ImpliesEmpty] = "An implied condition needs a condition name.",
        [NameClashBook] = "'{0}' is already a condition or effect of this system; a campaign condition needs a name of its own.",
        [NameClashVitals] = "'{0}' is a name the rules of this system use for a condition (dead, stable, concentrating, down or exhaustion); a campaign condition needs a name of its own.",
        [NameClashTranslation] = "'{0}' is what {2} calls '{1}'; a campaign condition needs a name of its own.",
        [NameClashCampaign] = "'{0}' is already a condition of this campaign; each needs a name of its own.",
        [IdEmpty] = "A condition needs an id of its own.",
        [IdTaken] = "Another condition of this campaign already has the id '{0}'; each needs an id of its own.",
        [ModifierShape] = "'modifiers' is a list of {{ target, amount, type }}; '{0}' is not one.",
        [ModifierKey] = "A modifier is written as {{ target, amount, type }}; '{0}' is not part of it.",
        [TargetEmpty] = "A modifier needs a target.",
        [TargetUnknown] = "'{0}' is not a number this system's sheet has, so the effect would do nothing.",
        [AmountEmpty] = "A modifier needs an amount.",
        [AmountUnreadable] = "'{0}' cannot be read: {1}",
        [AmountValueUnvalued] = "'{0}' reads value, but this condition has no value.",
        [AmountEdgeUnread] = "'{0}' only works on an attack, a saving throw, a check or initiative, not on '{1}'.",
        [AmountDiceUnread] = "'{0}' is dice, but no roll of the sheet rules reads '{1}' as dice, so it would count for nothing.",
        [TypeUnknown] = "'{0}' is not one of this system's modifier types.",
        [EndsShape] = "'ends' is written as {{ rounds, turn }} or {{ moment, times }}; '{0}' is not part of it.",
        [EndsDate] = "A campaign has no calendar yet, so 'ends' cannot take '{0}'. Use rounds, or a moment such as a rest.",
        [EndsKind] = "'ends' needs exactly one of rounds or moment.",
        [EndsRounds] = "Rounds run from 1 to {1} and are whole, not '{0}'.",
        [EndsTimes] = "'times' is a whole number from 1 to {1}, not '{0}'.",
        [EndsTimesMoment] = "'times' counts a moment: it goes with 'moment', not with rounds.",
        [EndsTurn] = "'turn' is end or start, not '{0}'.",
        [EndsTurnMoment] = "'turn' goes with rounds; an ending at a moment has none.",
        [EndsMoment] = "'{0}' is not a rest or a moment this system declares.",
        [EndsOnValued] = "A valued condition has no 'ends': its value is its ending (value.decrease steps it down by itself).",
        [ValueShape] = "'value' is written as {{ max, decrease: {{ on, by }} }}; '{0}' is not part of it.",
        [ValueKeyWritten] = "A campaign condition's value key is not written: the app gives it one of its own.",
        [ImpliesShape] = "An implied condition is a name or {{ condition, value, stays }}; '{0}' is not part of it.",
        [ImpliesCampaign] = "'{0}' is a campaign condition; a campaign condition may imply only a condition or an effect of the system.",
        [ImpliesUnknown] = "'{0}' is not a condition or an effect of this system that a campaign condition may imply.",
        [ImpliesValue] = "Implying '{0}' cannot set a value: it has no value of its own, or it is the exhaustion level.",
        [TooManyModifiers] = "A condition has at most {1} modifiers, not {0}.",
        [TooManyImplies] = "A condition implies at most {1} conditions, not {0}.",
        [LoaderDicePool] = "'{0}' is dice, but '{1}' is read by a pool roll, where an amount is a number of dice.",
        [LoaderKeyClash] = "The key '{0}' of this condition's value is already used by another part of the sheet; a condition's value needs a key of its own.",
        [LoaderKeyShared] = "The key '{0}' is already the value of '{1}'; each valued condition needs its own key.",
        [LoaderKeyExhaustion] = "The key '{0}' is the exhaustion level's; a condition's value needs a key of its own.",
        [LoaderMaxUnreadable] = "The highest value '{0}' cannot be read: {1}",
        [LoaderDecreaseOn] = "'{0}' is not turnEnd, turnStart, a rest or a moment this system declares.",
        [LoaderDecreaseBy] = "The step down must be 1 or more.",
        [LoaderRouting] = "The target '{0}' is claimed by both the sheet rules and a sheet kind, so the condition would count twice. Give the sheet kind's value or the sheet-rules number another name.",
        [LoaderImpliesTwice] = "'{0}' is implied twice by '{1}'.",
        [LoaderStaysUnderValued] = "'stays' is not allowed under '{0}', which is valued: it ends by its number (a drop or the stepper), and a stay is written only when it is removed.",
        [LoaderStaysOnValued] = "'stays' is for a condition with no value; '{0}' is valued.",
        [LoaderAboveMax] = "The value {0} is above the highest '{1}' goes ({2}).",
        [LoaderValueUnreadable] = "The value '{0}' cannot be read: {1}",
        [Loader] = "{0}"
    };

    /// <summary>The English text of <paramref name="key"/> over <paramref name="args"/>.</summary>
    public static string English(string key, IReadOnlyList<object?> args) =>
        string.Format(CultureInfo.InvariantCulture, Formats.TryGetValue(key, out var format) ? format : key, args.ToArray());
}

/// <summary>An entry of a campaign condition type read as the engine reads a book condition: its effect, and what else the condition is.
/// <see cref="Problems"/> are what the reading itself found (a shape it could not read); <see cref="CampaignConditions.Check"/> adds the rest.
/// <see cref="UnreadModifiers"/> are the places in <c>modifiers</c> that were not a map: <see cref="Effect"/> holds an empty modifier there, so the others keep the
/// index they were written at.</summary>
public sealed record CampaignConditionRead(ConditionEffectDefinition Effect, CampaignConditionDefinition Definition, IReadOnlyList<CampaignConditionProblem> Problems)
{
    public IReadOnlySet<int> UnreadModifiers { get; init; } = new HashSet<int>();

    /// <summary>Whether <c>ends</c> wrote <c>rounds</c> that could not be read (already a problem), so it is not also "no kind of ending".</summary>
    public bool RoundsUnreadable { get; init; }
}

/// <summary>
/// Conditions a campaign wrote itself (docs/CAMPAIGN_CONDITIONS_DESIGN.md): a homebrew entry of the type a system marks <c>campaignConditions</c> is read
/// (<see cref="Read"/>), checked (<see cref="Check"/>) and merged into the definition the campaign reads (<see cref="Merge"/>), where it goes through
/// the same code as a book condition. Pure: nothing here changes a definition it is given.
/// </summary>
public static class CampaignConditions
{
    /// <summary>The <c>PackId</c> prefix of a campaign's own entries (<c>HomebrewEntryDocument.PackIdPrefix</c>, which Codex.Persistence owns; a test holds the two together).
    /// Only such entries become campaign conditions; a pack entry of the type stays a book condition's text.</summary>
    public const string HomebrewPackPrefix = "homebrew:";

    public const int MaxNameLength = 60;
    public const int MaxModifiers = 12;
    public const int MaxImplies = 6;
    public const int MaxRounds = 100;

    /// <summary>The most times a moment ending may count (<c>ends: { moment, times }</c>).</summary>
    public const int MaxTimes = 30;

    /// <summary>The property keys an entry of the type reserves for the condition; the type's own <c>fields</c> may not use them.</summary>
    public static readonly IReadOnlyList<string> ReservedKeys = new[] { "modifiers", "value", "implies", "ends" };

    /// <summary>The keys a campaign condition's modifier may write (3.2 of the design): the rest of <see cref="ModifierDefinition"/> is the system's.</summary>
    public static readonly IReadOnlyList<string> ModifierKeys = new[] { "target", "amount", "type" };

    /// <summary>The key a campaign condition's value is kept under: from the entry's id, which never changes, so a rename does not orphan a stored value.</summary>
    public static string KeyOf(string entryId) => "condition_homebrew_" + SheetConditions.Slug(entryId);

    /// <summary>Whether two entry ids are one id to the engine: they give the same value key (<see cref="KeyOf"/>), so "My-Hex" and "my_hex" would share a stored value.</summary>
    public static bool SameId(string? a, string? b) => a != null && b != null && string.Equals(KeyOf(a), KeyOf(b), StringComparison.Ordinal);

    /// <summary>How a place's or encounter's list (<c>LocationDocument.Conditions</c>) names a campaign condition: <c>homebrew:&lt;EntryId&gt;</c>, never its name, which a rename would change.
    /// A book condition is listed by its rules name, which never has this prefix.</summary>
    public const string ListPrefix = "homebrew:";

    /// <summary>The list item for the campaign condition with this entry id.</summary>
    public static string ListReference(string entryId) => ListPrefix + entryId;

    /// <summary>The entry id a list item names, or null when the item is a book condition's name.</summary>
    public static string? ListEntryId(string item) =>
        item.StartsWith(ListPrefix, StringComparison.Ordinal) && item.Length > ListPrefix.Length ? item[ListPrefix.Length..] : null;

    /// <summary>Whether <paramref name="entry"/> is a campaign's own (a homebrew entry) rather than a pack's.</summary>
    public static bool IsHomebrew(ContentEntry entry) => entry.PackId.StartsWith(HomebrewPackPrefix, StringComparison.Ordinal);

    /// <summary>The content type of the system whose homebrew entries are the campaign's conditions, or null: the system has none.</summary>
    public static ContentTypeDefinition? TypeOf(SystemDefinition system) => system.EntityTypes.FirstOrDefault(t => t.CampaignConditions);

    // ---- Reading ----

    /// <summary>
    /// Turns an entry into a <see cref="ConditionEffectDefinition"/> (<c>modifiers</c> as <c>{ target, amount, type }</c>, <c>value</c>, <c>implies</c> as
    /// <c>ConditionImplicationConverter</c> reads it: a name or a map) and a <see cref="CampaignConditionDefinition"/> (the entry's id, name and
    /// description, and <c>ends</c>). Total: what cannot be read comes back as a problem, and the rest is still read. A <c>modifiers</c> that is no list, or an item of
    /// it that is no map, is a problem at the place it was written; so is a key a modifier may not write. A <c>value.key</c> written in the entry is kept
    /// (and refused by <see cref="Check"/>); <see cref="Merge"/> replaces it.
    /// </summary>
    public static CampaignConditionRead Read(ContentEntry entry)
    {
        var name = (entry.Name ?? string.Empty).Trim();
        var problems = new List<CampaignConditionProblem>();
        void Problem(string path, string key, params object?[] args) => problems.Add(new CampaignConditionProblem(entry.Id, name, path, key, args));

        var properties = YamlValues.NormalizeMap(entry.Properties);
        var effect = new ConditionEffectDefinition();
        var unread = new HashSet<int>();

        if (properties.TryGetValue("modifiers", out var rawModifiers))
        {
            if (rawModifiers is IEnumerable<object> list)
            {
                var index = 0;
                foreach (var item in list)
                {
                    var at = $"modifiers[{index}]";
                    if (item is IDictionary<string, object> map)
                    {
                        foreach (var key in map.Keys.Where(k => !ModifierKeys.Contains(k, StringComparer.Ordinal))) Problem(at, CampaignConditionProblems.ModifierKey, key);
                        effect.Modifiers.Add(new ModifierDefinition
                        {
                            Target = Text(map.TryGetValue("target", out var target) ? target : null) ?? string.Empty,
                            Amount = Text(map.TryGetValue("amount", out var amount) ? amount : null) ?? string.Empty,
                            Type = Text(map.TryGetValue("type", out var rawType) ? rawType : null) is { Length: > 0 } type ? type : null
                        });
                    }
                    else
                    {
                        unread.Add(index);
                        effect.Modifiers.Add(new ModifierDefinition { Target = string.Empty, Amount = "0" });
                        Problem(at, CampaignConditionProblems.ModifierShape, item);
                    }

                    index++;
                }
            }
            else
            {
                Problem("modifiers", CampaignConditionProblems.ModifierShape, rawModifiers);
            }
        }

        if (properties.TryGetValue("value", out var rawValue)) effect.Value = ReadValue(rawValue, Problem);
        ReadImplies(properties.GetValueOrDefault("implies"), effect, Problem);

        var roundsUnreadable = false;
        var definition = new CampaignConditionDefinition
        {
            EntryId = entry.Id,
            Name = name,
            Description = entry.Description,
            Ends = properties.TryGetValue("ends", out var rawEnds) ? ReadEnds(rawEnds, Problem, out roundsUnreadable) : null
        };
        return new CampaignConditionRead(effect, definition, problems) { UnreadModifiers = unread, RoundsUnreadable = roundsUnreadable };
    }

    private static ConditionValueDefinition? ReadValue(object? raw, Action<string, string, object?[]> problem)
    {
        if (raw is false) return null;
        var value = new ConditionValueDefinition();
        if (raw is true) return value;
        if (raw is not IDictionary<string, object> map)
        {
            problem("value", CampaignConditionProblems.ValueShape, new object?[] { raw });
            return value;
        }

        foreach (var (key, item) in map)
        {
            switch (key)
            {
                case "max": value.Max = Text(item); break;
                case "key": value.Key = Text(item); break;
                case "decrease" when item is IDictionary<string, object> decrease:
                    var by = decrease.TryGetValue("by", out var rawBy) ? YamlValues.ToNumber(rawBy) : 1;
                    if (by is not { } whole || whole % 1 != 0 || whole > int.MaxValue || whole < int.MinValue)
                    {
                        problem("value.decrease.by", CampaignConditionProblems.ValueShape, new object?[] { "by" });
                        by = 1;
                    }

                    value.Decrease = new ConditionDecreaseDefinition { On = decrease.TryGetValue("on", out var on) ? Text(on) ?? string.Empty : string.Empty, By = (int)by.Value };
                    foreach (var extra in decrease.Keys.Where(k => k is not ("on" or "by"))) problem("value.decrease", CampaignConditionProblems.ValueShape, new object?[] { extra });
                    break;
                default:
                    problem("value", CampaignConditionProblems.ValueShape, new object?[] { key });
                    break;
            }
        }

        return value;
    }

    private static void ReadImplies(object? raw, ConditionEffectDefinition effect, Action<string, string, object?[]> problem)
    {
        if (raw == null) return;
        var items = raw is IEnumerable<object> many && raw is not string && raw is not IDictionary<string, object> ? many.ToList() : new List<object> { raw };
        for (var i = 0; i < items.Count; i++)
        {
            var at = $"implies[{i}]";
            switch (items[i])
            {
                case string name:
                    effect.Implies.Add(new ConditionImplication { Condition = name.Trim() });
                    break;
                case IDictionary<string, object> map:
                    var item = new ConditionImplication();
                    foreach (var (key, value) in map)
                    {
                        switch (key.ToLowerInvariant())
                        {
                            case "condition": item.Condition = Text(value) ?? string.Empty; break;
                            case "value": item.Value = Text(value); break;
                            case "stays":
                                if (value is bool stays) item.Stays = stays;
                                else problem(at, CampaignConditionProblems.ImpliesShape, new object?[] { "stays" });
                                break;
                            default:
                                problem(at, CampaignConditionProblems.ImpliesShape, new object?[] { key });
                                break;
                        }
                    }

                    effect.Implies.Add(item);
                    break;
                default:
                    problem(at, CampaignConditionProblems.ImpliesShape, new object?[] { items[i] });
                    break;
            }
        }
    }

    private static ConditionEnding? ReadEnds(object? raw, Action<string, string, object?[]> problem, out bool roundsUnreadable)
    {
        roundsUnreadable = false;
        if (raw is not IDictionary<string, object> map)
        {
            problem("ends", CampaignConditionProblems.EndsShape, new object?[] { raw });
            return null;
        }

        var ending = new ConditionEnding();
        var hadDate = false;
        var hadTurn = false;
        foreach (var (key, value) in map)
        {
            switch (key.ToLowerInvariant())
            {
                case "rounds":
                    if (YamlValues.ToNumber(value) is { } rounds && double.IsFinite(rounds) && rounds % 1 == 0 && Math.Abs(rounds) < int.MaxValue) ending.Rounds = (int)rounds;
                    else
                    {
                        roundsUnreadable = true;
                        problem("ends.rounds", CampaignConditionProblems.EndsRounds, new object?[] { Text(value), MaxRounds });
                    }

                    break;
                case "turn":
                    hadTurn = true;
                    var turn = Text(value) ?? string.Empty;
                    ending.Turn = turn.Equals("end", StringComparison.OrdinalIgnoreCase) ? "end" : turn.Equals("start", StringComparison.OrdinalIgnoreCase) ? "start" : turn;
                    break;
                case "moment":
                    ending.Moment = Text(value);
                    break;
                case "times":
                    // Unreadable is said here, once; Check then sees no number and says nothing more of it.
                    if (YamlValues.ToNumber(value) is { } times && double.IsFinite(times) && times % 1 == 0 && Math.Abs(times) < int.MaxValue) ending.Times = (int)times;
                    else problem("ends.times", CampaignConditionProblems.EndsTimes, new object?[] { Text(value), MaxTimes });
                    break;
                case "date" or "days":
                    hadDate = true;
                    problem("ends", CampaignConditionProblems.EndsDate, new object?[] { key });
                    break;
                default:
                    problem("ends", CampaignConditionProblems.EndsShape, new object?[] { key });
                    break;
            }
        }

        if (hadTurn && !string.IsNullOrWhiteSpace(ending.Moment)) problem("ends.turn", CampaignConditionProblems.EndsTurnMoment, Array.Empty<object?>());

        // A date is refused in full: no ending is left to also say "needs one kind".
        return hadDate && ending.Rounds == null && ending.Moment == null ? null : ending;
    }

    private static string? Text(object? value) => value == null ? null : Convert.ToString(value, CultureInfo.InvariantCulture)?.Trim();

    // ---- Checking ----

    /// <summary>
    /// Everything wrong with <paramref name="entry"/> as a condition of the campaign whose definition is <paramref name="system"/>; none: it can be merged. The loader's
    /// own condition checks (<see cref="ConditionEffectChecks"/> and <c>ImplicationChecks</c>) run on a copy of <paramref name="system"/> that holds the condition, and
    /// what they find about it is kept, at the entry (<see cref="CampaignConditionProblem.Path"/> is where in the entry); then the campaign's own, which accept exactly what
    /// <see cref="ConditionVocabulary"/> offers:
    /// the id (a new entry may not take the id of a campaign condition <paramref name="system"/> holds; a blank one is allowed, a new entry before its first save),
    /// the name (empty, over 60 characters, or one that clashes with a book condition or effect, a vitals name, a translated label of those in any language the
    /// system ships, or another campaign condition), each modifier's keys (<c>target</c>, <c>amount</c>, <c>type</c>), target, amount (a number, or a formula that reads, with <c>value</c> only on
    /// a valued condition, or dice where a roll of the sheet rules reads the target) and type, the ending (one kind, rounds 1 to 100, a moment of the table, none on a valued condition,
    /// no date, no <c>turn</c> with a moment), a <c>value.key</c> written, an implied name the vocabulary does not list (a vitals name, another campaign condition) or a value on one that
    /// takes none, and at most 12 modifiers and 6 implied conditions.
    /// <paramref name="system"/> may already hold other campaign conditions (a merged definition): their names are the ones this one may not take. With
    /// <paramref name="editing"/> the entry is a new version of the campaign condition of the same id that <paramref name="system"/> holds, which is then not "another": its id and name are
    /// its own; without it, an id <paramref name="system"/> holds is taken.
    /// </summary>
    public static IReadOnlyList<CampaignConditionProblem> Check(SystemDefinition system, ContentEntry entry, bool editing = false)
    {
        var read = Read(entry);
        var problems = new List<CampaignConditionProblem>(read.Problems);
        var definition = read.Definition;
        var effect = read.Effect;
        var name = definition.Name;
        void Problem(string path, string key, params object?[] args) => problems.Add(new CampaignConditionProblem(entry.Id, name, path, key, args));

        // The id and the name. A blank id is a new entry that has not been saved: it is compared by name only.
        var identity = problems.Count;
        var blank = string.IsNullOrWhiteSpace(entry.Id);
        if (!blank && !editing && system.CampaignConditions.Any(c => SameId(c.EntryId, entry.Id))) Problem(string.Empty, CampaignConditionProblems.IdTaken, entry.Id);
        var self = editing && !blank ? entry.Id : null;
        if (name.Length == 0) Problem("name", CampaignConditionProblems.NameEmpty);
        else if (name.Length > MaxNameLength) Problem("name", CampaignConditionProblems.NameTooLong, name, MaxNameLength);
        // A line of ':::' is a block marker of the text format (a secret block): in a name it would be stripped from what players read, and could leave the name empty.
        else if (name.Split('\n').Any(line => line.TrimStart().StartsWith(":::", StringComparison.Ordinal))) Problem("name", CampaignConditionProblems.NameMarker);
        else if (NameClash(system, self, name) is { } clash) Problem("name", clash.Key, clash.Args);
        var named = problems.Count == identity;

        var vocabulary = ConditionVocabulary.For(system);
        var targets = vocabulary.Targets.Select(t => t.Key).ToHashSet(StringComparer.Ordinal);

        // The modifiers.
        if (effect.Modifiers.Count > MaxModifiers) Problem("modifiers", CampaignConditionProblems.TooManyModifiers, effect.Modifiers.Count, MaxModifiers);
        var valued = effect.Value != null;
        for (var i = 0; i < effect.Modifiers.Count; i++)
        {
            if (read.UnreadModifiers.Contains(i)) continue;
            var m = effect.Modifiers[i];
            var at = $"modifiers[{i}]";
            if (m.Target.Length == 0) Problem(at, CampaignConditionProblems.TargetEmpty);
            else if (!targets.Contains(m.Target)) Problem(at, CampaignConditionProblems.TargetUnknown, m.Target);

            if (m.Amount.Trim().Length == 0) Problem(at, CampaignConditionProblems.AmountEmpty);
            else if (AmountProblem(system, m, valued) is { } amount) Problem(at, amount.Key, amount.Args);

            if (m.Type != null && !vocabulary.ModifierTypes.Contains(m.Type, StringComparer.Ordinal)) Problem(at, CampaignConditionProblems.TypeUnknown, m.Type);
        }

        // The ending, the value and what it implies.
        if (definition.Ends is { } ends) EndingProblems(vocabulary, ends, valued, read.RoundsUnreadable, Problem);
        else if (read.RoundsUnreadable) { /* said by Read */ }
        if (effect.Value is { Key.Length: > 0 }) Problem("value.key", CampaignConditionProblems.ValueKeyWritten);
        if (effect.Implies.Count > MaxImplies) Problem("implies", CampaignConditionProblems.TooManyImplies, effect.Implies.Count, MaxImplies);
        var campaignNames = system.CampaignConditions.Select(c => c.Name).Append(name).ToList();
        var impliesSaid = new HashSet<int>();
        for (var i = 0; i < effect.Implies.Count; i++)
        {
            var item = effect.Implies[i];
            var at = $"implies[{i}]";
            if (string.IsNullOrWhiteSpace(item.Condition))
            {
                // The loader says this too, in English only; this key says it in the reader's language and the loader's copy is skipped.
                impliesSaid.Add(i);
                Problem(at, CampaignConditionProblems.ImpliesEmpty);
                continue;
            }

            if (vocabulary.Implied.FirstOrDefault(v => string.Equals(v.Name, item.Condition, StringComparison.OrdinalIgnoreCase)) is not { } listed)
            {
                impliesSaid.Add(i);
                if (campaignNames.Any(c => string.Equals(c, item.Condition, StringComparison.OrdinalIgnoreCase))) Problem(at, CampaignConditionProblems.ImpliesCampaign, item.Condition);
                else Problem(at, CampaignConditionProblems.ImpliesUnknown, item.Condition);
            }
            else if (!string.IsNullOrWhiteSpace(item.Value) && !listed.ValueAllowed)
            {
                impliesSaid.Add(i);
                Problem(at, CampaignConditionProblems.ImpliesValue, listed.Name);
            }
        }

        // The loader's own checks, on a copy of the system that holds the condition. Not with a name or an id that clashes: the copy would take the other condition's place.
        if (named)
        {
            var withCondition = system.WithCampaignConditions(new[] { (definition, Prepared(effect, entry.Id)) });
            var prefix = $"conditionEffects.{name}";
            foreach (var message in ConditionEffectChecks.Problems(withCondition).Concat(ImplicationChecks.Problems(withCondition)))
            {
                if (!message.StartsWith(prefix + ".", StringComparison.Ordinal)) continue;
                var end = message.IndexOfAny(new[] { ':', ' ' }, prefix.Length);
                var path = message[(prefix.Length + 1)..(end < 0 ? message.Length : end)];
                // What the vocabulary already said about an implied item is not said twice.
                if (ImpliesIndex.Match(path) is { Success: true } hit && impliesSaid.Contains(int.Parse(hit.Groups[1].Value, CultureInfo.InvariantCulture))) continue;
                var tail = end < 0 ? string.Empty : message[end..].TrimStart(':', ' ');
                var (key, args) = LoaderProblem(path, tail) ?? (CampaignConditionProblems.Loader, new object?[] { message });
                problems.Add(new CampaignConditionProblem(entry.Id, name, path, key, args));
            }
        }

        return problems;
    }

    private static readonly Regex ImpliesIndex = new(@"^implies\[(\d+)\]", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private const RegexOptions LoaderOptions = RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.Singleline;

    // The loader's wording of each check a campaign condition can fail, read back into a key and its arguments. The wording is pinned by the loader's own tests, and each
    // pattern is matched to it by CampaignConditionLoaderProblemTests; a message that matches none stays the one Loader key, whole.
    private static readonly (string Path, Regex Pattern, string Key)[] LoaderWordings =
    {
        ("modifiers[", new Regex(@"^""(?<a>.*)"" is dice, but ""(?<t>.*)"" is read by a pool roll, where an amount is a number of dice\.$", LoaderOptions), CampaignConditionProblems.LoaderDicePool),
        ("modifiers[", new Regex(@"^the target '(?<t>.*)' is claimed by both sheetRules and a sheet kind, so the condition would count twice\. ", LoaderOptions), CampaignConditionProblems.LoaderRouting),
        ("value", new Regex(@"^the key '(?<k>.*)' clashes with .*; a condition's value needs a key of its own\.$", LoaderOptions), CampaignConditionProblems.LoaderKeyClash),
        ("value", new Regex(@"^the key '(?<k>.*)' is also the value of '(?<o>.*)'; each valued condition needs its own key\.$", LoaderOptions), CampaignConditionProblems.LoaderKeyShared),
        ("value", new Regex(@"^the key '(?<k>.*)' is the exhaustion level's \(vitals\.exhaustion\); a condition's value needs a key of its own\.$", LoaderOptions), CampaignConditionProblems.LoaderKeyExhaustion),
        ("value.max", new Regex(@"^'(?<m>.*)' cannot be read: (?<e>.*)$", LoaderOptions), CampaignConditionProblems.LoaderMaxUnreadable),
        ("value.decrease.on", new Regex(@"^'(?<o>.*)' is not turnEnd, turnStart, a rest or a moment this system declares\.$", LoaderOptions), CampaignConditionProblems.LoaderDecreaseOn),
        ("value.decrease.by", new Regex(@"^must be 1 or more\.$", LoaderOptions), CampaignConditionProblems.LoaderDecreaseBy),
        ("implies[", new Regex(@"^'(?<i>.*)' is implied twice by '(?<n>.*)'\.$", LoaderOptions), CampaignConditionProblems.LoaderImpliesTwice),
        ("implies[", new Regex(@"^'stays' is not allowed under '(?<n>.*)', which is valued: ", LoaderOptions), CampaignConditionProblems.LoaderStaysUnderValued),
        ("implies[", new Regex(@"^'stays' is for a condition with no value; '(?<i>.*)' is valued\.$", LoaderOptions), CampaignConditionProblems.LoaderStaysOnValued),
        ("implies[", new Regex(@"^value (?<v>.*) is above the highest '(?<i>.*)' goes \((?<m>.*)\)\.$", LoaderOptions), CampaignConditionProblems.LoaderAboveMax),
        ("implies[", new Regex(@"^'(?<v>.*)' cannot be read: (?<e>.*)$", LoaderOptions), CampaignConditionProblems.LoaderValueUnreadable),
    };

    /// <summary>The key and arguments of a loader problem at <paramref name="path"/> (<c>value.decrease.on</c>, <c>implies[1]</c>; <c>implies[1].value</c> for a value that cannot be read) whose text after the path
    /// is <paramref name="tail"/>: null when the wording is none the form knows (it is then shown whole, in English). The loader's text is not changed by this.</summary>
    internal static (string Key, object?[] Args)? LoaderProblem(string path, string tail)
    {
        foreach (var (at, pattern, key) in LoaderWordings)
        {
            if (!(at.EndsWith('[') ? path.StartsWith(at, StringComparison.Ordinal) : string.Equals(path, at, StringComparison.Ordinal))) continue;
            if (pattern.Match(tail) is not { Success: true } match) continue;
            string G(string group) => match.Groups[group].Value;
            return key switch
            {
                CampaignConditionProblems.LoaderDicePool => (key, new object?[] { G("a"), G("t") }),
                CampaignConditionProblems.LoaderRouting => (key, new object?[] { G("t") }),
                CampaignConditionProblems.LoaderKeyClash or CampaignConditionProblems.LoaderKeyExhaustion => (key, new object?[] { G("k") }),
                CampaignConditionProblems.LoaderKeyShared => (key, new object?[] { G("k"), G("o") }),
                CampaignConditionProblems.LoaderMaxUnreadable => (key, new object?[] { G("m"), G("e") }),
                CampaignConditionProblems.LoaderDecreaseOn => (key, new object?[] { G("o") }),
                CampaignConditionProblems.LoaderDecreaseBy => (key, Array.Empty<object?>()),
                CampaignConditionProblems.LoaderImpliesTwice => (key, new object?[] { G("i"), G("n") }),
                CampaignConditionProblems.LoaderStaysUnderValued => (key, new object?[] { G("n") }),
                CampaignConditionProblems.LoaderStaysOnValued => (key, new object?[] { G("i") }),
                CampaignConditionProblems.LoaderAboveMax => (key, new object?[] { G("v"), G("i"), G("m") }),
                _ => (key, new object?[] { G("v"), G("e") })
            };
        }

        return null;
    }

    private static (string Key, object?[] Args)? NameClash(SystemDefinition system, string? selfId, string name)
    {
        bool Same(string? other) => other != null && string.Equals(other.Trim(), name, StringComparison.OrdinalIgnoreCase);
        var campaign = system.CampaignConditions.Select(c => c.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (system.Conditions.Concat(system.Effects).Any(Same) || system.ConditionEffects.Keys.Any(k => Same(k) && !campaign.Contains(k))) return (CampaignConditionProblems.NameClashBook, new object?[] { name });
        if (VitalsNames(system).Any(Same)) return (CampaignConditionProblems.NameClashVitals, new object?[] { name });
        // The maps CanonicalOption turns a name typed in the reader's language back through: values (where the vitals names are translated) and conditions.
        var bookNames = system.Conditions.Concat(system.Effects).Concat(VitalsNames(system)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var (language, translation) in system.Translations)
        {
            foreach (var (book, label) in translation.Conditions.Concat(translation.Values.Where(v => bookNames.Contains(v.Key))))
            {
                if (Same(label)) return (CampaignConditionProblems.NameClashTranslation, new object?[] { name, book, language });
            }
        }

        return system.CampaignConditions.Any(c => c.EntryId != selfId && Same(c.Name))
            ? (CampaignConditionProblems.NameClashCampaign, new object?[] { name })
            : null;
    }

    /// <summary>The condition names the vitals rules use: concentrating, exhaustion, and the down, dead and stable ones.</summary>
    internal static IEnumerable<string> VitalsNames(SystemDefinition system)
    {
        if (system.Vitals is not { } vitals) yield break;
        foreach (var name in new[] { vitals.Concentration?.Condition, vitals.Exhaustion?.Condition, vitals.Down?.Condition, vitals.Down?.DeadCondition, vitals.Down?.StableCondition })
        {
            if (!string.IsNullOrWhiteSpace(name)) yield return name;
        }
    }

    /// <summary>Whether a modifier of a condition reaches something at all: a target the sheet-rules side knows (<see cref="SheetRuleEngine.KindOf(SystemDefinition, string)"/>:
    /// armor class, hit points, a derived value, a Number field, a published ranked key, a roll target), one a named roll of the system reads (<c>modifiers('...')</c>, which
    /// every roll can), or, with sheet kinds, one of <see cref="SheetConditions.KindTargets"/>. The engine skips any other without a word. This is the wide test the load warning makes
    /// of a book condition; <see cref="Check"/> of a campaign condition is narrower, as <see cref="ConditionVocabulary"/> is.</summary>
    public static bool TargetKnown(SystemDefinition system, string target) => new TargetReader(system).Known(target);

    private sealed class TargetReader(SystemDefinition system)
    {
        private IReadOnlySet<string>? _kind;
        private HashSet<string>? _rolls;

        public bool Known(string target)
        {
            if (SheetRuleEngine.KindOf(system, target) != SheetRuleEngine.TargetKind.Unknown) return true;
            _rolls ??= system.Rolls.SelectMany(r => RollTargets.Of(system, r)).ToHashSet(StringComparer.Ordinal);
            if (_rolls.Contains(target)) return true;
            // Only a system with sheet kinds reads a kind's own targets (its values, tracks and keyed entries).
            if (system.SheetKinds.Count == 0) return false;
            _kind ??= SheetConditions.KindTargets(system);
            return _kind.Contains(target);
        }
    }

    /// <summary>The modifiers of the book's own conditions and effects whose target nothing reads: one line each (<c>conditionEffects.Name.modifiers[i]: ...</c>), the wide check of
    /// <see cref="TargetKnown"/> run on the system's own. Any campaign conditions the definition holds are not looked at. The loader reports it as a load warning, not an error:
    /// every shipped system passes, but minimal systems and third-party ones name targets they have no sheet for.</summary>
    public static IEnumerable<string> UnknownTargets(SystemDefinition system)
    {
        var reader = new TargetReader(system);
        var campaign = system.CampaignConditions.Select(c => c.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, effect) in system.ConditionEffects)
        {
            if (campaign.Contains(name)) continue;
            for (var i = 0; i < effect.Modifiers.Count; i++)
            {
                var target = effect.Modifiers[i].Target;
                if (target.Length > 0 && !reader.Known(target))
                {
                    yield return $"conditionEffects.{name}.modifiers[{i}]: {CampaignConditionProblems.English(CampaignConditionProblems.TargetUnknown, new object?[] { target })}";
                }
            }
        }
    }

    // The word `value` as a formula reads it: a name of its own, not part of a longer one, a member (x.value) or text in quotes.
    private static readonly Regex ValueWord = new(@"(?<![\w.])value(?![\w])", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex Quoted = new(@"'[^']*'|""[^""]*""", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static (string Key, object?[] Args)? AmountProblem(SystemDefinition system, ModifierDefinition modifier, bool valued)
    {
        var amount = modifier.Amount.Trim();
        if (double.TryParse(amount, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
        {
            return double.IsFinite(number) ? null : (CampaignConditionProblems.AmountUnreadable, new object?[] { amount, "it is not a finite number." });
        }

        if (RollEdges.Parse(amount) != null)
        {
            return RollEdges.Reaches(system, modifier.Target) ? null : (CampaignConditionProblems.AmountEdgeUnread, new object?[] { amount, modifier.Target });
        }

        if (OptInChecks.DiceAmount().IsMatch(amount))
        {
            // On a target a pool roll reads, the opt-in check already says an amount is a number of dice there.
            if (RollTargets.PoolTargets(system).Contains(modifier.Target)) return null;
            // Dice are only added to a roll by the sheet rules (a roll site). A sheet kind works an always-on amount out as a number (SheetModel.Reached), so dice there count for nothing.
            return SheetRuleEngine.KindOf(system, modifier.Target) == SheetRuleEngine.TargetKind.Roll ? null : (CampaignConditionProblems.AmountDiceUnread, new object?[] { amount, modifier.Target });
        }

        if (SheetFormulas.For(system).Check(amount) is { } error) return (CampaignConditionProblems.AmountUnreadable, new object?[] { amount, error });
        if (!valued && ValueWord.IsMatch(Quoted.Replace(amount, string.Empty))) return (CampaignConditionProblems.AmountValueUnvalued, new object?[] { amount });
        return null;
    }

    private static void EndingProblems(ConditionVocabulary vocabulary, ConditionEnding ends, bool valued, bool roundsUnreadable, Action<string, string, object?[]> problem)
    {
        if (valued) problem("ends", CampaignConditionProblems.EndsOnValued, Array.Empty<object?>());
        if ((ends.Rounds != null || roundsUnreadable ? 1 : 0) + (string.IsNullOrWhiteSpace(ends.Moment) ? 0 : 1) != 1) problem("ends", CampaignConditionProblems.EndsKind, Array.Empty<object?>());
        if (ends.Rounds is { } rounds && (rounds < 1 || rounds > MaxRounds)) problem("ends.rounds", CampaignConditionProblems.EndsRounds, new object?[] { rounds, MaxRounds });
        if (ends.Times is { } times)
        {
            if (times < 1 || times > MaxTimes) problem("ends.times", CampaignConditionProblems.EndsTimes, new object?[] { times, MaxTimes });
            // With no moment and no rounds the ending is already "no kind"; 'times' only needs its own word when rounds are what it is beside.
            if (string.IsNullOrWhiteSpace(ends.Moment) && (ends.Rounds != null || roundsUnreadable)) problem("ends.times", CampaignConditionProblems.EndsTimesMoment, Array.Empty<object?>());
        }

        if (!ends.Turn.Equals("end", StringComparison.Ordinal) && !ends.Turn.Equals("start", StringComparison.Ordinal)) problem("ends.turn", CampaignConditionProblems.EndsTurn, new object?[] { ends.Turn });
        // A rest or a moment of the table, as the vocabulary lists them (a moment that only a script offers is no time of the table, and nothing ends a status at initiative).
        if (!string.IsNullOrWhiteSpace(ends.Moment) && !vocabulary.EndMoments.Any(m => string.Equals(m.Key, ends.Moment, StringComparison.OrdinalIgnoreCase)))
        {
            problem("ends.moment", CampaignConditionProblems.EndsMoment, new object?[] { ends.Moment });
        }
    }

    /// <summary>The effect as a campaign's definition holds it: a valued condition's value key is the entry's (<see cref="KeyOf"/>), whatever was written.</summary>
    private static ConditionEffectDefinition Prepared(ConditionEffectDefinition effect, string entryId)
    {
        if (effect.Value is { } value) value.Key = KeyOf(entryId);
        return effect;
    }

    // ---- Merging ----

    /// <summary>
    /// The system with the campaign's conditions added: <see cref="SystemDefinition.ConditionEffects"/> holds the book's and the campaign's,
    /// <see cref="SystemDefinition.CampaignConditions"/> lists the campaign's; <c>Conditions</c> and <c>Effects</c> stay the book's lists. Only a homebrew entry
    /// (<see cref="IsHomebrew"/>) of the type the system marks <c>campaignConditions</c> counts; any other entry is ignored. The entries are taken in a fixed order, ordinal by
    /// id and then by name, so the input order never changes the result. Each is checked (<see cref="Check"/>) against the conditions already in; one that fails is left out whole and
    /// reported, so of two with one name the first by that order stays. A blank id, or an id already merged, is left out too. A valued condition's key is <see cref="KeyOf"/>.
    /// Pure; <paramref name="canonical"/> is never changed. Merge the canonical definition, then localize the merged copy
    /// (<see cref="SystemDefinition.Localize"/> of it holds the campaign conditions); the copy has a localized cache of its own. With nothing to add, the merged definition
    /// is <paramref name="canonical"/> itself, so a caller must not change what it gets back. Callers keep the ids of a campaign's entries unique; a duplicate is reported, not repaired.
    /// </summary>
    public static (SystemDefinition Merged, IReadOnlyList<CampaignConditionProblem> LeftOut) Merge(SystemDefinition canonical, IEnumerable<ContentEntry> entries)
    {
        var leftOut = new List<CampaignConditionProblem>();
        if (TypeOf(canonical) is not { } type) return (canonical, leftOut);

        var merged = canonical;
        var ids = new HashSet<string>(StringComparer.Ordinal); // value keys: ids that give one key are one id
        var ordered = entries
            .Where(e => IsHomebrew(e) && string.Equals(e.Type, type.Type, StringComparison.OrdinalIgnoreCase))
            .OrderBy(e => e.Id ?? string.Empty, StringComparer.Ordinal)
            .ThenBy(e => (e.Name ?? string.Empty).Trim(), StringComparer.Ordinal);
        foreach (var entry in ordered)
        {
            var name = (entry.Name ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(entry.Id))
            {
                leftOut.Add(new CampaignConditionProblem(entry.Id ?? string.Empty, name, string.Empty, CampaignConditionProblems.IdEmpty, Array.Empty<object?>()));
                continue;
            }

            if (!ids.Add(KeyOf(entry.Id)))
            {
                leftOut.Add(new CampaignConditionProblem(entry.Id, name, string.Empty, CampaignConditionProblems.IdTaken, new object?[] { entry.Id }));
                continue;
            }

            var problems = Check(merged, entry);
            if (problems.Count > 0)
            {
                leftOut.AddRange(problems);
                continue;
            }

            var read = Read(entry);
            merged = merged.WithCampaignConditions(new[] { (read.Definition, Prepared(read.Effect, entry.Id)) });
        }

        return (merged, leftOut);
    }
}
