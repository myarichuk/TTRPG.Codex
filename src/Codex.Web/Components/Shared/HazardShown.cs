using Codex.Core.Systems;
using Codex.Localization;
using Codex.Persistence;
using Codex.Persistence.Runtime;
using Codex.Plugin.Abstractions;

namespace Codex.Web.Components.Shared;

/// <summary>
/// What a placed hazard's ways, other methods and routine steps read as in the reader's language (the pack's translation of the entry), for display only. The English entry
/// stays what the rules, the route keys and the commands use: every list here is the English list, index for index, with the words laid over the rows the translation also
/// has. A row is paired with its translation by the data the rules read (its id, check, DC, <c>after</c>, rank, successes and set-off keys), never by position alone, so a
/// translation that lacks a route leaves that route in English and does not move another route's words onto it. A routine step has no data of its own but <c>strikes</c>,
/// so steps are paired by position and only when both lists have the same steps in the same order of strikes; otherwise the routine reads in English.
/// </summary>
public sealed class HazardShown
{
    private static readonly IReadOnlyDictionary<string, string> NoWords = new Dictionary<string, string>();

    private HazardShown(IReadOnlyList<HazardRoute> detect, IReadOnlyList<HazardRoute> disarm, IReadOnlyList<HazardRoute> methods, IReadOnlyList<HazardStep> routine,
        IReadOnlyDictionary<string, string> detectWords, IReadOnlyDictionary<string, string> disarmWords, IReadOnlyDictionary<string, string> stepWords,
        IReadOnlyList<string> conditions, IReadOnlyList<string> detectKeys)
    {
        _detectKeys = detectKeys;
        Detect = detect;
        Disarm = disarm;
        Methods = methods;
        Routine = routine;
        _detectWords = detectWords;
        _disarmWords = disarmWords;
        _stepWords = stepWords;
        _conditions = conditions;
    }

    // The entry's own condition names, in the order the command joins them into one text (Hazard.Conditions), so that text can be read back name by name.
    private readonly IReadOnlyList<string> _conditions;

    // The keys the commands use for the English detect routes (id, else name, else check), index for index with <see cref="Detect"/>: what a "comes after" refusal stored.
    private readonly IReadOnlyList<string> _detectKeys;

    // One map for each kind of thing a status line names, so a disarm line never takes a detect route's wording (two routes may share an English name).
    private readonly IReadOnlyDictionary<string, string> _detectWords, _disarmWords, _stepWords;

    /// <summary>The English lists as the translation words them, the same length and order as <see cref="HazardNumbers.NoticeRoutes"/>, <see cref="HazardNumbers.DisableRoutes"/>,
    /// <see cref="HazardNumbers.Methods"/> and <see cref="HazardNumbers.Routine"/> over the English numbers. Only the route's name, action, needs and text (and a step's name and
    /// description) differ from the English row.</summary>
    public IReadOnlyList<HazardRoute> Detect { get; }

    public IReadOnlyList<HazardRoute> Disarm { get; }

    public IReadOnlyList<HazardRoute> Methods { get; }

    public IReadOnlyList<HazardStep> Routine { get; }

    /// <summary>The words for a hazard read twice: <paramref name="numbers"/> from the entry as the rules read it, <paramref name="translated"/> from the translated entry over the
    /// same levels (null when the page is in English, or the pack has no translation of it).</summary>
    public static HazardShown Of(IReadOnlyDictionary<string, object> numbers, IReadOnlyDictionary<string, object>? translated, HazardDefinition hazard)
    {
        var detect = HazardNumbers.NoticeRoutes(numbers, hazard);
        var disarm = HazardNumbers.DisableRoutes(numbers, hazard);
        var methods = HazardNumbers.Methods(numbers, hazard);
        var routine = HazardNumbers.Routine(numbers, hazard);
        var conditions = HazardNumbers.Conditions(numbers, hazard).Select(c => c.Name).ToList();
        var detectKeys = detect.Select(HazardRoutes.KeyOf).ToList();
        if (translated == null) return new HazardShown(detect, disarm, methods, routine, NoWords, NoWords, NoWords, conditions, detectKeys);

        var shownDetect = Lay(detect, HazardNumbers.NoticeRoutes(translated, hazard));
        var shownDisarm = Lay(disarm, HazardNumbers.DisableRoutes(translated, hazard));
        var shownMethods = Lay(methods, HazardNumbers.Methods(translated, hazard));
        var shownRoutine = Lay(routine, HazardNumbers.Routine(translated, hazard));
        return new HazardShown(shownDetect, shownDisarm, shownMethods, shownRoutine,
            WordsOf(detect.Zip(shownDetect, (e, s) => (e.Shown, s.Shown))), WordsOf(disarm.Zip(shownDisarm, (e, s) => (e.Shown, s.Shown))),
            WordsOf(routine.Zip(shownRoutine, (e, s) => (e.Name, s.Name))), conditions, detectKeys);
    }

    // English word to shown word, where they differ. Two rows with one English word and different translations are ambiguous: that word stays English.
    private static IReadOnlyDictionary<string, string> WordsOf(IEnumerable<(string English, string Shown)> pairs)
    {
        var words = new Dictionary<string, string>(StringComparer.Ordinal);
        var ambiguous = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (english, shown) in pairs)
        {
            if (english.Length == 0 || shown.Length == 0) continue;
            if (words.TryGetValue(english, out var earlier) && earlier != shown) ambiguous.Add(english);
            words[english] = shown;
        }

        foreach (var word in ambiguous) words.Remove(word);
        words.Where(w => w.Key == w.Value).Select(w => w.Key).ToList().ForEach(k => words.Remove(k));
        return words;
    }

    /// <summary>The panel's own status lines for what a command said: the hazard's name and the route and step words in the reader's language. What the command stored in the
    /// shared log is untouched (the messages are copied, never changed). The name is the message's own first argument, a game-master term keyed by the entry's name.</summary>
    /// <param name="action">What the command was: a route's words are the detect list's for a Find and the disarm list's for a Disable (a step's, for a routine step); any other
    /// action, or none (an undo), names no route.</param>
    /// <param name="terms">The game terms the session log already says in the reader's language (<see cref="Codex.Web.Services.EventTerms"/>): damage types, conditions, degrees, the
    /// system's words and the rest, tried after the hazard's own name.</param>
    public IReadOnlyList<string> Lines(IEnumerable<EventMessage>? parts, Localizer l, string englishName, string? shownName, HazardAction? action = null, EventTermText? terms = null)
    {
        if (parts == null) return Array.Empty<string>();
        var lines = new List<string>();
        foreach (var part in parts)
        {
            var copy = new EventMessage { Key = part.Key, Args = part.Args.ToList(), Kinds = part.Kinds.ToList(), Inner = part.Inner };
            var words = part.Key is "Hazard.Step" or "Hazard.StepOn" ? _stepWords : action switch
            {
                HazardAction.Find => _detectWords,
                HazardAction.Disable => _disarmWords,
                _ => NoWords
            };
            if (RouteArgument(part.Key) is { } at && at < copy.Args.Count && copy.Kinds.ElementAtOrDefault(at) is null or { Length: 0 }
                && words.TryGetValue(copy.Args[at], out var word))
            {
                copy.Args[at] = word;
            }

            Plain(copy, terms);
            lines.Add(copy.Render(l, (kind, key) =>
                kind == EventTerm.GmOnlyKind && key == englishName && !string.IsNullOrWhiteSpace(shownName) ? shownName : terms?.Invoke(kind, key)));
        }

        return lines;
    }

    // The arguments the command stores as plain text although they are game words, said in the reader's language on this copy only. Each is changed only when it can be read
    // back reliably from what the entry and the system say; otherwise it stays as stored.
    private void Plain(EventMessage copy, EventTermText? terms)
    {
        switch (copy.Key)
        {
            // The rank a route asks for (the system's label, or its key): the system's translation of that rank says it.
            case "Hazard.Refused.RankTooLow" when copy.Args.Count > 2 && copy.Kinds.ElementAtOrDefault(2) is null or { Length: 0 }:
                if (terms == null) break;
                if (copy.Kinds.Count == 0) copy.Kinds.AddRange(copy.Args.Select(_ => string.Empty));
                copy.Kinds[2] = Codex.Web.Services.EventTerms.RankKind + ":" + copy.Args[2];
                break;
            // The route it comes after is stored by its id; the page names it as the route is named on the panel.
            case "Hazard.Refused.Locked" when copy.Args.Count > 2 && copy.Kinds.ElementAtOrDefault(2) is null or { Length: 0 }:
                // The stored key is the English route's (its id, else its name or check), so it is found in the English keys and the shown route is the one at the same place.
                if (_detectKeys.ToList().IndexOf(copy.Args[2]) is var at and >= 0 && at < Detect.Count && Detect[at].Shown.Length > 0) copy.Args[2] = Detect[at].Shown;
                break;
            // The conditions are the entry's own names joined by commas: read back only when the text is exactly that list, then each name is the system's word for it.
            case "Hazard.Conditions" when copy.Args.Count > 2 && copy.Kinds.ElementAtOrDefault(2) is null or { Length: 0 }:
                if (terms == null || _conditions.Count == 0 || copy.Args[2] != string.Join(", ", _conditions)) break;
                copy.Args[2] = string.Join(", ", _conditions.Select(c => terms(EventTerm.ConditionKind, c) ?? c));
                break;
        }
    }

    // Which argument of a hazard message is a route's or a step's name (the first is the hazard).
    private static int? RouteArgument(string key) => key switch
    {
        "Hazard.Refused.Locked" or "Hazard.Refused.RankTooLow" or "Hazard.Step" or "Hazard.StepOn" => 1,
        "Hazard.Missed" or "Hazard.Noticed" or "Hazard.NoRoll" => 2,
        _ => null
    };

    // The data of a route the rules read; the words (name, action, needs, text) are what a translation changes.
    private static bool SameRoute(HazardRoute a, HazardRoute b) =>
        a.Id == b.Id && a.Check == b.Check && a.Dc == b.Dc && a.After == b.After && a.Rank == b.Rank && a.Successes == b.Successes && a.Passive == b.Passive
        && a.TriggersOn.SequenceEqual(b.TriggersOn);

    private static IReadOnlyList<HazardRoute> Lay(IReadOnlyList<HazardRoute> english, IReadOnlyList<HazardRoute> translated)
    {
        var shown = new List<HazardRoute>(english.Count);
        for (var i = 0; i < english.Count; i++)
        {
            var route = english[i];
            // The routes of the English list that have this data, and those of the translation: exactly one each is a pair. Rows that cannot be told apart by their data (no
            // id, same check and numbers) or that the translation lacks stay English; order is never used to pair them.
            var ours = english.Count(e => SameRoute(route, e));
            var theirs = translated.Where(t => SameRoute(route, t)).ToList();
            var pair = ours == 1 && theirs.Count == 1 ? theirs[0] : null;
            shown.Add(pair == null ? route : route with
            {
                Name = pair.Name ?? route.Name, Action = pair.Action ?? route.Action, Needs = pair.Needs ?? route.Needs, Text = pair.Text ?? route.Text
            });
        }

        return shown;
    }

    private static IReadOnlyList<HazardStep> Lay(IReadOnlyList<HazardStep> english, IReadOnlyList<HazardStep> translated) =>
        english.Count == translated.Count && english.Zip(translated).All(p => p.First.Strikes == p.Second.Strikes)
            ? english.Zip(translated, (e, t) => e with { Name = t.Name.Length > 0 ? t.Name : e.Name, Description = t.Description.Length > 0 ? t.Description : e.Description }).ToList()
            : english;
}
