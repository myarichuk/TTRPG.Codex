using System.Globalization;
using Codex.Localization;

namespace Codex.Runtime;

/// <summary>
/// One sentence of the session log as a resource key plus its arguments, so each reader sees it in their own
/// language. Names, numbers and ids are arguments; the words around them live in <c>Strings.Event*.resx</c>
/// under the key <c>Event.&lt;Key&gt;</c>.
/// </summary>
public class EventMessage
{
    public string Key { get; set; } = string.Empty;
    public List<string> Args { get; set; } = new();

    /// <summary>For each argument that is a game term (<see cref="EventTerm"/>), <c>kind:key</c>; empty for plain arguments.
    /// The argument itself keeps the English text, shown when the reader's language has no translation for the term.
    /// Empty when no argument is a term.</summary>
    public List<string> Kinds { get; set; } = new();

    /// <summary>Messages rendered, joined with ", " and passed as the last argument (a rest's list of effects).</summary>
    public List<EventMessage> Inner { get; set; } = new();

    public static EventMessage Of(string key, params object?[] args)
    {
        var message = new EventMessage { Key = key };
        foreach (var arg in args)
        {
            if (arg is EventTerm term)
            {
                message.Args.Add(term.Text);
                message.Kinds.Add($"{term.Kind}:{term.Key}");
            }
            else
            {
                message.Args.Add(Convert.ToString(arg, CultureInfo.InvariantCulture) ?? string.Empty);
                message.Kinds.Add(string.Empty);
            }
        }

        if (message.Kinds.All(k => k.Length == 0)) message.Kinds.Clear();
        return message;
    }

    public EventMessage With(IEnumerable<EventMessage> inner)
    {
        Inner.AddRange(inner);
        return this;
    }

    /// <param name="terms">Text to show for a term in the reader's language (kind, key), or null to show the stored English.</param>
    public string Render(Localizer l, EventTermText? terms = null)
    {
        var args = Args.Select((arg, i) => (object?)Term(i, arg, terms)).ToList();
        if (Inner.Count > 0)
        {
            args.Add(string.Join(", ", Inner.Select(m => m.Render(l, terms))));
        }

        return l.Get("Event." + Key, args.ToArray());
    }

    private string Term(int index, string text, EventTermText? terms)
    {
        if (terms == null || index >= Kinds.Count) return text;
        var colon = Kinds[index].IndexOf(':');
        return colon < 0 ? text : terms(Kinds[index][..colon], Kinds[index][(colon + 1)..]) ?? text;
    }
}

/// <summary>Text to show for a game term: <paramref name="kind"/> is one of the <see cref="EventTerm"/> kinds, <paramref name="key"/>
/// the value the rules know it by. Null when there is nothing better than the stored English.</summary>
public delegate string? EventTermText(string kind, string key);

/// <summary>An event argument the reader's language may name differently: a condition, a damage type, a rest, a resource,
/// a slot or a user. <see cref="Text"/> is the English shown when there is no translation.</summary>
public sealed record EventTerm(string Kind, string Key, string Text)
{
    public const string ConditionKind = "condition";
    public const string DamageTypeKind = "damage";
    public const string RestKind = "rest";
    public const string ResourceKind = "resource";
    public const string SlotKind = "slot";
    public const string UserKind = "user";

    /// <summary>What a roll bonus says in a roll's log line (a tick box's label): the key is the label and the feature it came from, joined by
    /// <see cref="BonusSeparator"/> (<see cref="Bonus"/>), as the roll's label is built from.</summary>
    public const string BonusKind = "bonus";

    /// <summary>Between a bonus's label and its source in the key of a <see cref="BonusKind"/> term (a control character, so no name holds it).</summary>
    public const char BonusSeparator = '\u001f';

    public static EventTerm Bonus(string label, string source) => new(BonusKind, label + BonusSeparator + source, label);

    /// <summary>A skill rank of the system, by its key or its label (what a hazard route asks for): the key is the text as the command had it.</summary>
    public const string RankKind = "rank";

    public static EventTerm Rank(string rank) => new(RankKind, rank, rank);

    /// <summary>Several conditions of the entry, each said as the system's word for it: the key is their names joined by <see cref="ListSeparator"/>, the text the names joined by ", ".</summary>
    public const string ConditionListKind = "conditions";

    /// <summary>Between the names in the key of a <see cref="ConditionListKind"/> term (a control character, so no name holds it).</summary>
    public const char ListSeparator = '\u001e';

    public static EventTerm ConditionList(IReadOnlyList<string> names) => new(ConditionListKind, string.Join(ListSeparator, names), string.Join(", ", names));

    /// <summary>A detect route of a pack's hazard entry, which the reader's language names as the entry's translation does: the key is the entry's type, its id, the placement's levels
    /// (empty for none) and the route's key (<c>HazardRoutes.KeyOf</c>), joined by <see cref="BonusSeparator"/>; the text is the route's English name. Only for an entry of a pack,
    /// never a homebrew one, which has no translation (and whose id could be a pack entry's).</summary>
    public const string RouteKind = "route";

    /// <summary>The list a route is of, as a fifth part of the key: <see cref="DisarmList"/> for a disarm route. A key of four parts is a detect route.</summary>
    public const string DisarmList = "disarm";

    public static EventTerm Route(string entryType, string entryId, string? levels, string routeKey, string englishName, string? list = null) =>
        new(RouteKind, string.Join(BonusSeparator, list == null ? new[] { entryType, entryId, levels ?? string.Empty, routeKey } : new[] { entryType, entryId, levels ?? string.Empty, routeKey, list }), englishName);

    /// <summary>A step of a complex hazard's routine: the key is the entry's type, its id, the placement's levels, the step's place in the English routine and its English name,
    /// joined by <see cref="BonusSeparator"/>; the text is the step's English name. The name is kept so a reader whose entry has changed since (a step added before it) does not
    /// get another step's words from the place. A pack's entry only, as <see cref="RouteKind"/>.</summary>
    public const string StepKind = "step";

    public static EventTerm Step(string entryType, string entryId, string? levels, int index, string englishName) =>
        new(StepKind, string.Join(BonusSeparator, entryType, entryId, levels ?? string.Empty, index.ToString(CultureInfo.InvariantCulture), englishName), englishName);

    /// <summary>An amount of dice a pool roll's bonus adds (the key is the signed number, <c>+1</c>), said as the reader says it (<c>+1d</c>).</summary>
    public const string DiceKind = "dice";

    /// <summary>A degree of a check (<c>criticalSuccess</c>...): each reader sees the word in their language; the stored text is English.</summary>
    public const string DegreeKind = "degree";

    public static EventTerm Degree(string outcome) => new(DegreeKind, outcome, outcome switch
    {
        "criticalSuccess" => "critical success",
        "success" => "success",
        "failure" => "failure",
        "criticalFailure" => "critical failure",
        _ => outcome
    });

    /// <summary>A word of the campaign's system: a track's label, an event's or a log line's key (overhaul step 6).</summary>
    public const string SystemKind = "system";

    /// <summary>A roll of the system with what was chosen for it ("Action roll: Skirmish, risky, standard"): the key is the words joined by <see cref="ListSeparator"/>, the roll's name
    /// first; each is said as the system's word for it.</summary>
    public const string RollKind = "roll";

    public static EventTerm Roll(string name, IReadOnlyList<string> choices) => new(RollKind, string.Join(ListSeparator, choices.Prepend(name)), RollWords(name, choices));

    /// <summary>A roll's name with its choices after it; the name alone when there were none.</summary>
    public static string RollWords(string name, IReadOnlyList<string> choices) => choices.Count == 0 ? name : $"{name}: {string.Join(", ", choices)}";

    /// <summary>An actor, by id: each reader sees the name they know it by (a stranger's public name), or "someone" for one
    /// they cannot see (F20). The stored text is the real name, the DM's.</summary>
    public const string ActorKind = "actor";

    /// <summary>An actor this reader cannot see, put in place of its name by <see cref="SessionEventRedactor"/>.</summary>
    public const string UnseenKind = "unseen";

    /// <summary>Something only the GM may know of (a clock kept for the GM): a message naming one is not in a player's log
    /// (<see cref="SessionEventRedactor"/>).</summary>
    public const string GmOnlyKind = "gm";

    /// <summary>A Library entry a roll was made with (a weapon, a spell), which the reader's language names as the pack's translation does. The key holds the English name too,
    /// so an entry that is another one under the same id (homebrew) keeps its own name.</summary>
    public const string EntryKind = "entry";

    public static EventTerm Entry(string type, string id, string englishName) => new(EntryKind, string.Join(BonusSeparator, type, id, englishName), englishName);

    /// <summary>A skill, or an attribute by its name or its short name, by its key in the system's sheet rules.</summary>
    public const string SkillKind = "skill";
    public const string AttributeKind = "attribute";
    public const string AttributeShortKind = "attributeShort";

    /// <summary>The saving throw of an attribute, by the attribute's key: its own name ("Fortitude") where the system gives one, else the attribute's, whole or short.</summary>
    public const string SaveKind = "saveOf";
    public const string SaveShortKind = "saveOfShort";

    /// <summary>What a roll's number or advantage comes from: a feature or a condition, by its name.</summary>
    public const string SourceKind = "source";

    public static EventTerm Source(string name) => new(SourceKind, name, name);

    public static EventTerm GmOnly(string text) => new(GmOnlyKind, text, text);

    public static EventTerm Condition(string name) => new(ConditionKind, name, name);
    public static EventTerm DamageType(string type) => new(DamageTypeKind, type, type);
    public static EventTerm Rest(string name) => new(RestKind, name, name);

    /// <summary>A moment the system declares (not a rest, which is <see cref="RestKind"/>): the key is the moment's key, the text its label as the system writes it. Each reader sees the
    /// label in the system's translation of their language (<c>moments:</c> in a translation file), or the stored text where it has none.</summary>
    public const string MomentKind = "moment";

    public static EventTerm Moment(string key, string label) => new(MomentKind, key, label);
    public static EventTerm Resource(string key, string label) => new(ResourceKind, key, label);
    public static EventTerm Slot(string key, string label) => new(SlotKind, key, label);
    public static EventTerm User(string userId) => new(UserKind, userId, userId);
    public static EventTerm Actor(string actorId, string name) => new(ActorKind, actorId, name);
}
