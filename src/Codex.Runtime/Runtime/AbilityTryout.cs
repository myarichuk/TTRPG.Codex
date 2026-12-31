using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Components;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Runtime;

/// <summary>How much of an ability the app plays: all that its text names, a part of it, or none of it.</summary>
public enum TryoutMark
{
    Works,
    Partly,
    TextOnly,

    /// <summary>Something in it was set up and failed.</summary>
    Broken
}

/// <summary>What one ability did when it was tried (<see cref="AbilityTryout"/>).</summary>
/// <param name="Name">The ability's name; an option of a choice is "Ability: Option".</param>
/// <param name="Text">What the entry says it does.</param>
/// <param name="Does">What the app did with it, seen on the sheet and at the table.</param>
/// <param name="Problems">What its data asks for and did not happen.</param>
/// <param name="Unbacked">Words of the system (a rest, a condition, a kind of damage) and dice its text names and nothing of its data does.</param>
public sealed record AbilityTryoutRow(string Name, int? Level, string Text, IReadOnlyList<EventMessage> Does, IReadOnlyList<EventMessage> Problems, IReadOnlyList<string> Unbacked)
{
    // A script that kept quiet, a bonus of nothing or uses that never return may be meant so, on this character at this moment: worth a look, not broken.
    private static readonly string[] Doubts = ["Tryout.Quiet.", "Tryout.ModifierNothing", "Tryout.NeverRefills", "Tryout.TwoButtons"];

    public TryoutMark Mark =>
        Problems.Any(p => !Doubts.Any(d => p.Key.StartsWith(d, StringComparison.Ordinal))) ? TryoutMark.Broken
        : Problems.Count > 0 || Unbacked.Count > 0 ? TryoutMark.Partly
        : Does.Count == 0 ? TryoutMark.TextOnly : TryoutMark.Works;
}

/// <summary>
/// Plays the abilities of an entry nobody has saved yet, so what the world builder says of them can be held against what they do (docs/WORLD_BUILDER.md, "Says and does"). A sample
/// character gets the entry the way a player would, the sheet rules work it out, and the abilities are used, refilled and their scripts raised by the table's own commands, on a table
/// made for it alone. What the text promises and the data does not is found by the system's own words: a guess, not a proof.
/// </summary>
public static partial class AbilityTryout
{
    private const int TopLevel = 20, Hurt = 5;
    private const string Hero = "sample";

    // What tells "fire damage" from "a camp fire", in the languages the app is in. A word the system gives a damage type is otherwise too common to say anything.
    private static readonly string[] DamageWords = { "damage", "resist", "immun", "vulnerab", "נזק", "עמיד", "חסינ", "урон", "сопротивл", "иммун", "уязвим" };

    private static readonly string[] SpellWords = { "spell", "заклинан", "לחש", "כישו" };

    // Deeds with no word of the system in them, which only healing (the first two) or a script and a resistance (the last) can play.
    private static readonly Regex[] Mends =
    {
        new(@"\b(?:regain|heal|recover)s?\b[^.;]{0,30}?(?:\d|equal to)[^.;]*?\bhit points?|\b(?:regain|recover)s? hit points? equal to|(?:восстанавлива|исцеля)\w*[^.;]{0,30}?(?:\d|равн)[^.;]*?хит\w*|(?:מחלימ|מרפא|משיב)\w*[^.;]{0,30}?(?:\d|השוו)[^.;]*?נקודות פגיעה", RegexOptions.IgnoreCase),
        new(@"\bdrops? to (?:1|one) hit points?(?: instead)?|(?:остаётся|остается|опуска\w+ до|падае\w+ до)[^.;]{0,12}\b1 хит\w*|(?:יורד\w*|נשאר\w*)[^.;]{0,12}נקודת פגיעה אחת", RegexOptions.IgnoreCase)
    };

    private static readonly Regex Softens = new(@"\breduc(?:e|es|ing) (?:the |that |this |any |all )?(?:\w+ )?damage|(?:уменьша|снижа)\w*[^.;]{0,20}урон\w*|מפחית\w*[^.;]{0,20}נזק", RegexOptions.IgnoreCase);

    private static readonly JsonSerializerOptions Plain = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <param name="shown">The system in the reader's language: what lists and numbers are called. The entry may be written in that language too.</param>
    /// <param name="library">Everything the campaign has, and the other entries of the proposal (<see cref="WithProposed"/>).</param>
    /// <param name="name">What the log calls the sample character.</param>
    public static async Task<IReadOnlyList<AbilityTryoutRow>> RunAsync(SystemDefinition system, SystemDefinition shown, IEntryResolver library, ComponentRegistry registry, ContentEntry entry, string name)
    {
        if (FeatureGrantVocabulary.For(system) is not { } vocabulary || vocabulary.CarrierFor(entry.Type) is not { } carrier) return Array.Empty<AbilityTryoutRow>();
        var tried = new Tried(system, shown, vocabulary, FeatureGrantVocabulary.For(shown) ?? vocabulary, new WithProposed(library, entry), registry, entry, name);
        var abilities = AbilityScripts.Abilities(system, entry);
        var sheet = tried.Sheet(LevelFor(abilities.Select(a => a.Data)));
        var rows = new List<AbilityTryoutRow>();
        var seen = new HashSet<(string, int?)>();

        // Each option of a choice is a feature only once it is picked, so the character is made once for each place in the longest list.
        var evaluation = tried.Engine.Recompute(sheet);
        var turns = Math.Max(evaluation.PendingChoices.Where(c => Mine(c) && c.IsRow).Select(c => c.Options.Count).DefaultIfEmpty(1).Max(), 1);
        for (var turn = 0; turn < turns; turn++)
        {
            var of = new Dictionary<string, object>(sheet);
            foreach (var choice in evaluation.PendingChoices.Where(c => Mine(c) && c.IsRow && c.Options.Count > 0))
            {
                of[choice.Key] = Enumerable.Range(0, Math.Min(choice.Count, choice.Options.Count)).Select(i => (object)choice.Options[(turn + i) % choice.Options.Count].Key).ToList();
            }

            foreach (var feature in tried.Engine.Recompute(of).Features.Where(f => ReferenceEquals(f.Source, entry)).ToList())
            {
                // A class is itself a feature too (the skills it lets a player pick), which is worth a line only when it gives something.
                var whole = feature.Level == null && carrier.WholeEntry && abilities.All(a => a.Name.Length == 0 || !feature.Name.StartsWith(a.Name, StringComparison.OrdinalIgnoreCase));
                if (whole && carrier.RowProperties.Count > 0 && !feature.Grants || !seen.Add((feature.Name, feature.Level))) continue;
                var data = whole && carrier.RowProperties.Count > 0 ? new Dictionary<string, object>(entry.Properties.Where(p => FeatureGrantData.GrantKeys.Contains(p.Key))) : DataOf(abilities, feature);
                rows.Add(await tried.TryAsync(of, feature, data));
            }
        }

        // A row the sheet never reads: no name, or a level nobody reaches.
        foreach (var (ability, data) in abilities.Where(a => a.Name.Length > 0 && !rows.Any(r => r.Name.Equals(a.Name, StringComparison.OrdinalIgnoreCase))))
        {
            rows.Add(new AbilityTryoutRow(ability, Whole(data, "level"), TextOf(data), [], [EventMessage.Of("Tryout.NotReached")], []));
        }

        // As the entry lists them, with a choice's options after it.
        var order = abilities.Select(a => a.Name).ToList();
        return rows.OrderBy(r => r.Level ?? 0).ThenBy(r => order.FindIndex(n => n.Length > 0 && (Same(r.Name, n) || r.Name.StartsWith(n + ": ", StringComparison.OrdinalIgnoreCase)))).ToList();

        bool Mine(PendingChoice choice) => ReferenceEquals(choice.Feature.Source, entry);
    }

    private static int LevelFor(IEnumerable<IDictionary<string, object>> abilities) =>
        Math.Clamp(abilities.SelectMany(a => Maps(a, "adds").Append(a)).Select(a => Whole(a, "level") ?? 0).DefaultIfEmpty(0).Max(), 5, TopLevel);

    /// <summary>The fields an ability was written with: its row's, those of the option a player picked, or the entry's own.</summary>
    private static IDictionary<string, object> DataOf(IReadOnlyList<(string Name, IDictionary<string, object> Data)> abilities, ActiveFeature feature)
    {
        foreach (var (name, data) in abilities.Where(a => a.Name.Length > 0).OrderByDescending(a => Whole(a.Data, "level") == feature.Level))
        {
            if (name.Equals(feature.Name, StringComparison.OrdinalIgnoreCase)) return data;
            if (feature.Name.StartsWith(name + ": ", StringComparison.OrdinalIgnoreCase) && Option(data, feature.Name[(name.Length + 2)..]) is { } option) return option;
        }

        var whole = abilities.FirstOrDefault(a => a.Name.Length == 0).Data ?? new Dictionary<string, object>();
        var colon = feature.Name.IndexOf(": ", StringComparison.Ordinal);
        return colon > 0 && Option(whole, feature.Name[(colon + 2)..]) is { } picked ? picked : whole;

        static IDictionary<string, object>? Option(IDictionary<string, object> data, string name) => Maps(data, "options").FirstOrDefault(o => Text(o, "name").Equals(name, StringComparison.OrdinalIgnoreCase));
    }

    private static IEnumerable<IDictionary<string, object>> Maps(IDictionary<string, object> data, string key) => data.TryGetValue(key, out var raw)
        ? raw is IDictionary<string, object> one ? new[] { one } : (raw as IEnumerable<object>)?.OfType<IDictionary<string, object>>() ?? [] : [];

    private static string Text(IDictionary<string, object> data, string key) => data.TryGetValue(key, out var value) ? Convert.ToString(value, CultureInfo.InvariantCulture)?.Trim() ?? string.Empty : string.Empty;
    private static string TextOf(IDictionary<string, object> data) => Text(data, "description");
    private static int? Whole(IDictionary<string, object> data, string key) => int.TryParse(Text(data, key), NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number : null;
    private static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);

    /// <summary>The words of the system, and the dice, that <paramref name="text"/> names and <paramref name="backing"/> (what the ability's data says) does not.</summary>
    internal static IReadOnlyList<string> Unbacked(FeatureGrantVocabulary words, SystemDefinition shown, string text, string backing, bool costs)
    {
        if (text.Length == 0) return [];
        var system = words.System;
        var terms = new List<(string Word, string Key, bool Damage)>();
        void Add(string key, string? label, bool damage = false)
        {
            foreach (var word in new[] { key, label }.OfType<string>().Where(w => w.Length > 2).Distinct(StringComparer.OrdinalIgnoreCase)) terms.Add((word, key, damage));
        }

        foreach (var rest in words.Rests) Add(rest, shown.DisplayValue(rest));
        foreach (var condition in system.Conditions) Add(condition, shown.DisplayCondition(condition));
        foreach (var type in system.Vitals?.Damage?.Types ?? []) Add(type, shown.DisplayValue(type), damage: true);
        foreach (var cost in words.ActionCosts) Add(cost, shown.DisplayValue(cost));
        // Nobody pays with hit points, and every other text names them.
        var health = SystemDefinition.PrimaryKeyOf(system);
        foreach (var pool in system.Resources.Where(r => r.Key != health)) Add(pool.Key, shown.Resources.FirstOrDefault(r => r.Key == pool.Key)?.Label);

        var found = new List<string>();
        foreach (var sentence in Sentences().Split(text))
        {
            var left = sentence;
            var damage = DamageWords.Any(w => sentence.Contains(w, StringComparison.OrdinalIgnoreCase));
            // The longest first, and each taken out: "bonus action" is not also an "action".
            foreach (var (word, key, isDamage) in terms.OrderByDescending(t => t.Word.Length))
            {
                var name = $@"(?<![\p{{L}}\d]){Regex.Escape(word)}(?![\p{{L}}\d])";
                var whole = new Regex(name, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                // "Takes no action" and "instead of falling unconscious" promise nothing.
                left = Regex.Replace(left, $@"(?<!\p{{L}})(?:(?:no|without|без|ללא|בלי)\s+(?:an?\s+)?|(?:instead of|вместо|במקום)\s+(?:\p{{L}}+\s+){{0,2}}){name}", " ", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                if (!whole.IsMatch(left)) continue;
                left = whole.Replace(left, " ");
                // What a use costs matters to an ability with a button; to any other the words are how a person plays it.
                if (isDamage && !damage || !costs && words.ActionCosts.Contains(key)) continue;
                if (terms.Where(t => t.Key == key).All(t => !backing.Contains(t.Word, StringComparison.OrdinalIgnoreCase))) found.Add(word);
            }

            found.AddRange(DiceIn().Matches(sentence).Select(m => m.Value).Where(d => !Rolls(d.ToLowerInvariant().Replace('к', 'd'))));
            if (!backing.Contains("heal", StringComparison.OrdinalIgnoreCase)) found.AddRange(Mends.Select(m => m.Match(sentence)).Where(m => m.Success).Select(m => m.Value));
            if (!backing.Contains("heal", StringComparison.OrdinalIgnoreCase) && !backing.Contains("resist", StringComparison.OrdinalIgnoreCase) && Softens.Match(sentence) is { Success: true } softens) found.Add(softens.Value);
        }

        return found.Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        // A script rolls 1d4 as ctx.d(4).
        bool Rolls(string dice) => backing.Contains(dice, StringComparison.OrdinalIgnoreCase) || Regex.IsMatch(backing, $@"\bd\(\s*{dice[(dice.IndexOf('d') + 1)..]}\s*\)");
    }

    [GeneratedRegex(@"(?<=[.!?;])\s|\n")]
    private static partial Regex Sentences();

    [GeneratedRegex(@"(?<![\p{L}\d])\d+[dDкК]\d+(?![\p{L}\d])")]
    private static partial Regex DiceIn();

    /// <summary>One entry being tried, and the character it is tried on.</summary>
    private sealed class Tried(SystemDefinition system, SystemDefinition shown, FeatureGrantVocabulary words, FeatureGrantVocabulary labels, IEntryResolver library, ComponentRegistry registry,
        ContentEntry entry, string name)
    {
        private readonly (string Type, string ClassType, string Property, int Level)? _subclasses = EntryOwners.Subclasses(system);

        public SheetRuleEngine Engine { get; } = new(system, library);

        private string LevelKey => system.FieldRoles.Level ?? "level";

        private string? ClassField => system.ActorFields.FirstOrDefault(f => _subclasses is { } s && Same(f.TargetEntityType ?? string.Empty, s.ClassType))?.Key;

        /// <summary>A character of <paramref name="level"/> with good scores who has the entry where a player's sheet would hold it, and a class: hit points and class levels need one.</summary>
        public Dictionary<string, object> Sheet(int level)
        {
            var sheet = ScriptTrial.Sample(system, name).Sheet;
            sheet[LevelKey] = (long)level;
            if (system.SheetRules?.Attributes != null) sheet[SheetRuleEngine.MethodKey] = "manual";
            foreach (var attribute in system.Attributes)
            {
                sheet.Remove(SheetRuleEngine.BasePrefix + attribute.Key);
                sheet[attribute.Key] = attribute.Modifier switch { AttributeDefinition.HalfMinusFiveRule => 16L, AttributeDefinition.ValueRule => 3L, _ => (long)attribute.Default };
            }

            if (ClassField is { } classField && _subclasses is { } types && library.Candidates(types.ClassType).FirstOrDefault() is { } any) sheet[classField] = any.Id;

            var rules = system.SheetRules!;
            string? TypeOf(FeatureSource source) => source.List != null ? rules.Lists.FirstOrDefault(l => l.Key == source.List)?.TargetEntityType : system.ActorFields.FirstOrDefault(f => f.Key == source.Field)?.TargetEntityType;
            // A list first: a field that takes the same type (a background's feat) may bring rules of its own.
            var place = rules.Features.Where(s => Same(TypeOf(s) ?? string.Empty, entry.Type) && s.Entries.Count == 0).OrderBy(s => s.List == null).First();
            if (place.List != null) sheet[place.List] = new List<object> { entry.Id };
            else sheet[place.Field!] = entry.Id;
            if (_subclasses is { } subclass && Same(entry.Type, subclass.Type) && ClassField is { } owner && Text(entry.Properties, subclass.Property) is { Length: > 0 } id) sheet[owner] = id;
            return sheet;
        }

        /// <summary>Worked out twice: spell slots are written onto the sheet after the abilities that are paid with them are read, so only the second time finds them.</summary>
        private SheetEvaluation Settled(Dictionary<string, object> sheet)
        {
            Engine.Recompute(sheet);
            return Engine.Recompute(sheet);
        }

        /// <param name="sheet">A character high enough for every ability of the entry; it is tried at the level it comes at, where its uses are what they start as.</param>
        public async Task<AbilityTryoutRow> TryAsync(Dictionary<string, object> sheet, ActiveFeature found, IDictionary<string, object> data)
        {
            sheet = new Dictionary<string, object>(sheet) { [LevelKey] = (long)Math.Max(LevelFor([data]), found.Level ?? 0) };
            var does = new List<EventMessage>();
            var problems = new List<EventMessage>();
            var evaluation = Settled(sheet);
            bool Mine(ActiveFeature f) => ReferenceEquals(f.Source, entry) && f.Name == found.Name && f.Level == found.Level;

            // What it is paid with may be another class's: the first class that has the pool plays it.
            if (found.Spends != null && !evaluation.Spenders.Any(s => Mine(s.Feature)) && _subclasses is { } types && !Same(entry.Type, types.ClassType) && !Same(entry.Type, types.Type) && ClassField is { } field)
            {
                foreach (var other in library.Candidates(types.ClassType))
                {
                    var asOther = new Dictionary<string, object>(sheet) { [field] = other.Id };
                    var seen = Settled(asOther);
                    if (!seen.Spenders.Any(s => Mine(s.Feature))) continue;
                    (sheet, evaluation) = (asOther, seen);
                    break;
                }
            }

            var feature = evaluation.Features.FirstOrDefault(Mine) ?? found;
            var counter = evaluation.Counters.FirstOrDefault(c => Mine(c.Feature));
            var spender = evaluation.Spenders.FirstOrDefault(s => Mine(s.Feature));

            if (evaluation.Warnings.Any(w => w.Key == "Actor.Rule.FeatureError" && w.Args is [string broken] && broken == feature.Name)) problems.Add(EventMessage.Of("Tryout.Unreadable"));
            await UsesAsync(sheet, feature, counter, evaluation, does, problems);
            await SpendsAsync(sheet, feature, spender, does, problems);
            // Nothing ties a counter to a payment from elsewhere: the player gets one button for each.
            if (counter != null && spender?.Cost.Key is { } paid && paid != counter.Key) problems.Add(EventMessage.Of("Tryout.TwoButtons"));
            if (feature.Takes is { } takes) does.Add(EventMessage.Of("Tryout.Takes", Word(takes)));
            if (counter?.Heals is { } heals) does.Add(EventMessage.Of(counter.HealsTemporary ? "Tryout.HealsTemporary" : counter.HealsAtZero ? "Tryout.HealsAtZero" : "Tryout.Heals", heals));
            if (feature.Imposes != null) Imposes(counter?.Imposes ?? spender?.Imposes ?? new ImposedOnUse(null, null, ImposedCondition.Read(system, feature.Imposes.Conditions)), does, problems);
            foreach (var modifier in feature.Modifiers) Modifier(modifier, feature, evaluation, does, problems);
            foreach (var adds in feature.Adds.GroupBy(a => a.Choice != null ? (object)a : (a.To, a.IsFreeCasting))) Adds(adds.ToList(), sheet, does, problems);
            foreach (var choice in evaluation.PendingChoices.Concat(evaluation.MadeChoices).Where(c => c.IsRow && Mine(c.Feature)))
            {
                does.Add(EventMessage.Of("Tryout.Options", Math.Min(choice.Count, choice.Options.Count), string.Join(", ", choice.Options.Select(o => o.Label))));
            }

            if (found.Level == null) Fields(evaluation, does);
            if (feature.Script is { Length: > 0 } script) await ScriptAsync(sheet, feature, data, script, does, problems);

            // What a class gives by itself has no text of its own: the entry's is about the whole class.
            var says = TextOf(data) is { Length: > 0 } text ? text : ReferenceEquals(data, entry.Properties) || found.Level != null ? feature.Description ?? string.Empty : string.Empty;
            // The slots are in a table of the class, not in the feature that tells of them, which comes with the first of them.
            var refilled = string.Empty;
            if (does.Count == 0 && problems.Count == 0 && found.Level != null && SpellWords.Any(w => says.Contains(w, StringComparison.OrdinalIgnoreCase)) && Slots(evaluation, found.Level.Value) is { } pool)
            {
                var label = shown.SheetRules?.SlotPools.FirstOrDefault(p => p.Key == pool.Rule.Key)?.Label ?? pool.Rule.Label;
                does.Add(EventMessage.Of("Tryout.Slots", label, string.Join(", ", pool.Max.OrderBy(m => m.Key).Select(m => $"{m.Key}: {m.Value}"))));
                refilled = " " + string.Join(" ", pool.Rule.RecoversOn);
            }

            // An ability that does nothing is all for the players to do by hand: naming the words one by one would say no more.
            var unbacked = does.Count == 0 ? [] : Unbacked(words, shown, says,
                JsonSerializer.Serialize(data.Where(p => p.Key is not ("name" or "description")).ToDictionary(p => p.Key, p => p.Value), Plain) + " " + counter?.Heals + (counter?.HealsTemporary == true ? " " + SystemDefinition.TemporaryKeyOf(system) : string.Empty) + " " + Behind(feature, spender, evaluation) + refilled,
                feature.Takes == null && (counter != null || spender != null));
            return new AbilityTryoutRow(feature.Name, feature.Level, says, does, problems, unbacked);
        }

        /// <summary>What the sheet reads from a background's own fields: the skills it trains and the choices it leaves.</summary>
        private void Fields(SheetEvaluation evaluation, List<EventMessage> does)
        {
            if (system.SheetRules!.Skills is not { } rules || system.ActorFields.FirstOrDefault(f => f.Key == rules.BackgroundField)?.TargetEntityType is not { } type || !Same(type, entry.Type)) return;
            string Label(string key) => shown.FindType(entry.Type)?.Fields.FirstOrDefault(f => f.Key == key)?.Label ?? key;
            var trained = evaluation.Skills.Where(s => s.Sources?.Any(x => x.Kind == RankSourceKinds.Background && x.Name == entry.Name) == true).Select(s => s.Label).ToList();
            if (trained.Count > 0) does.Add(EventMessage.Of("Tryout.Adds", string.Join(", ", trained), Label(rules.BackgroundProperty)));
            foreach (var choice in evaluation.PendingChoices.Where(c => !c.IsRow && c.Target == "skills" && ReferenceEquals(c.Feature.Source, entry) && c.Feature.Name != entry.Name)) does.Add(EventMessage.Of("Tryout.AddsChoice", choice.Count, choice.Label));
        }

        /// <summary>The spell slots the class being tried gives by its table from <paramref name="level"/> on; null for anything else.</summary>
        private SlotPool? Slots(SheetEvaluation evaluation, int level) => system.SheetRules!.SlotPools
            .Where(rule => rule.Sources.Count == 0 && system.ActorFields.FirstOrDefault(f => f.Key == rule.Field)?.TargetEntityType is { } type && Same(type, entry.Type) && Maps(entry.Properties, rule.Table).Min(row => Whole(row, "level")) == level)
            .Select(rule => evaluation.SlotPools.FirstOrDefault(p => p.Rule == rule)).FirstOrDefault(p => p is { Max.Count: > 0 });

        /// <summary>What the ability brings by what it names: when the pool it spends from comes back, and what the conditions it puts on a target do.</summary>
        private string Behind(ActiveFeature feature, FeatureSpender? spender, SheetEvaluation evaluation)
        {
            var said = new List<string>();
            if (spender?.Cost.Key is { } key)
            {
                said.AddRange(evaluation.Counters.Where(c => c.Key == key).SelectMany(c => (c.Recovers ?? []).Select(r => r.On)));
                said.AddRange(system.SheetRules!.SlotPools.Where(p => p.Owns(key)).SelectMany(p => p.RecoversOn));
            }

            foreach (var condition in feature.Imposes is { } imposes ? ImposedCondition.Read(system, imposes.Conditions) : [])
            {
                if (!system.ConditionEffects.TryGetValue(condition.Name, out var effect)) continue;
                said.AddRange(effect.Implies.Select(i => i.Condition));
                said.AddRange(effect.Modifiers.Select(m => m.Amount));
            }

            return string.Join(" ", said);
        }

        /// <summary>Uses it once, then spends it all and lets each time that should refill it pass.</summary>
        private async Task UsesAsync(Dictionary<string, object> sheet, ActiveFeature feature, FeatureCounter? counter, SheetEvaluation evaluation, List<EventMessage> does, List<EventMessage> problems)
        {
            if (feature.Uses == null) return;
            if (counter == null && evaluation.Counters.FirstOrDefault(c => c.Key == SheetRuleEngine.UsesKeyOf(feature)) is { } shared)
            {
                does.Add(EventMessage.Of("Tryout.Shares", EventTerm.Source(shared.Label)));
                return;
            }

            if (counter is not { Max: > 0 })
            {
                problems.Add(EventMessage.Of("Tryout.NoUses", feature.Uses.Max));
                return;
            }

            await using (var table = Seat(sheet, counter))
            {
                await table.EnqueueAsync(new AdjustResourceCommand(Hero, counter.Key, -1, counter.Label));
                if (Left(table, counter.Key) == counter.Max - 1) does.Add(EventMessage.Of("Tryout.Uses", counter.Max, counter.Max - 1));
                else problems.Add(EventMessage.Of("Tryout.UseFailed"));
            }

            var refills = (counter.Recovers ?? []).Select(r => r.On).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var on in refills.Where(r => !Same(r, SystemMoments.Manual)))
            {
                await using var table = Seat(sheet, counter);
                table.GetEntity(Hero)!.Value.Get<ResourcePoolComponent>().Set(counter.Key, 0);
                await table.EnqueueAsync(ScriptTrial.Moment(system, table, Hero, on));
                var after = Left(table, counter.Key);
                if (after > 0) does.Add(EventMessage.Of("Tryout.Refills", Time(on), after, counter.Max));
                else problems.Add(EventMessage.Of("Tryout.RefillFailed", Time(on)));
            }

            if (refills.Any(r => Same(r, SystemMoments.Manual)) || counter.GmRegain) does.Add(EventMessage.Of("Tryout.RefillsByHand"));
            else if (refills.Count == 0) problems.Add(EventMessage.Of("Tryout.NeverRefills"));
        }

        private async Task SpendsAsync(Dictionary<string, object> sheet, ActiveFeature feature, FeatureSpender? spender, List<EventMessage> does, List<EventMessage> problems)
        {
            if (spender?.Cost.Key is { } key)
            {
                var slots = system.SheetRules!.SlotPools.FirstOrDefault(p => p.Owns(key));
                var pool = EventTerm.Slot(key, slots != null ? $"{slots.Label} {key[(slots.Key.Length + 1)..]}" : spender.Cost.Label ?? key);
                await using var table = Seat(sheet);
                if (table.GetEntity(Hero)!.Value.Get<ResourcePoolComponent>() is var pools && Left(table, key) < spender.Cost.Amount) pools.Set(key, spender.Cost.Amount);
                var before = Left(table, key);
                await table.EnqueueAsync(new AdjustResourceCommand(Hero, key, -spender.Cost.Amount, spender.Cost.Label ?? key));
                if (Left(table, key) == before - spender.Cost.Amount) does.Add(EventMessage.Of(spender.Ask ? "Tryout.SpendsAsk" : "Tryout.Spends", spender.Cost.Amount, pool, before, before - spender.Cost.Amount));
                else problems.Add(EventMessage.Of("Tryout.UseFailed"));
            }
            else if (spender != null) does.Add(EventMessage.Of("Tryout.AtWill"));
            else if (feature.Spends is { } spends)
            {
                // The pool of a subclass or a feat no sample character has is still a pool; one nothing has is a promise.
                var known = SystemParts.UnknownPools(system, entry, SystemParts.CarrierTypes(system).SelectMany(library.Candidates)).All(u => u.Key != spends.Key);
                (known ? does : problems).Add(EventMessage.Of(known ? "Tryout.SpendsElsewhere" : "Tryout.NoPool", spends.Amount, spends.Key));
            }
        }

        private static void Imposes(ImposedOnUse imposes, List<EventMessage> does, List<EventMessage> problems)
        {
            if (imposes.Conditions.Count == 0) problems.Add(EventMessage.Of("Tryout.ImposesNothing"));
            else if (imposes is { Save: { } save, SaveDc: { } dc }) does.Add(EventMessage.Of("Tryout.ImposesSave", Conditions(), new EventTerm(EventTerm.SaveKind, save, save), dc));
            else does.Add(EventMessage.Of("Tryout.Imposes", Conditions()));

            EventTerm Conditions() => EventTerm.ConditionList(imposes.Conditions.Select(c => c.Name).ToList());
        }

        private void Modifier(FeatureModifier modifier, ActiveFeature feature, SheetEvaluation evaluation, List<EventMessage> does, List<EventMessage> problems)
        {
            var atRoll = RollSiteTargets.IsRollTarget(system, modifier.Target);
            var target = atRoll ? null : labels.Targets.FirstOrDefault(t => Same(t.Key, modifier.Target))?.Label;
            if (target == null && !atRoll)
            {
                problems.Add(EventMessage.Of("Tryout.NoTarget", modifier.Target));
                return;
            }

            var amount = int.TryParse(modifier.Amount, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var plain) ? Signed(plain) : modifier.Amount;
            if (modifier.When is { Length: > 0 } when) amount += $" ({when})";
            if (atRoll) does.Add(AtRoll(modifier.Target, amount));
            else if (modifier.OptIn == null)
            {
                // Armor class keeps its own list of what went into it.
                var reached = evaluation.Granted.FirstOrDefault(g => ReferenceEquals(g.Feature.Source, entry) && g.Feature.Name == feature.Name && Same(g.Target, modifier.Target))?.Amount
                    ?? (Same(modifier.Target, system.SheetRules!.ArmorClass?.Key ?? string.Empty) ? evaluation.ArmorClass?.Parts.FirstOrDefault(p => p.Kind is "bonus" or "defense" && p.Label == feature.Name)?.Value : null);
                var type = modifier.Type ?? string.Empty;
                if (reached is { } value and not 0)
                {
                    does.Add(words.FloorTypes.Contains(type) ? EventMessage.Of("Tryout.AtLeast", target, value) : words.CeilingTypes.Contains(type) ? EventMessage.Of("Tryout.AtMost", target, value) : EventMessage.Of("Tryout.Modifier", target, Signed(value)));
                }
                // A defense like another the sample character's class already has.
                else if (words.FloorTypes.Contains(type) || words.CeilingTypes.Contains(type)) does.Add(EventMessage.Of("Tryout.NoBetter", target, amount));
                else if (modifier.When is { Length: > 0 }) does.Add(EventMessage.Of("Tryout.ModifierWhen", target, amount));
                else problems.Add(EventMessage.Of("Tryout.ModifierNothing", target, amount));
            }
            else does.Add(EventMessage.Of("Tryout.ModifierWhen", target, amount));

            if (modifier.OptIn is { } offer) does.Add(EventMessage.Of("Tryout.OptIn", offer.Label));
        }

        private static string Signed(int amount) => amount.ToString("+0;-0;0", CultureInfo.InvariantCulture);

        /// <summary>A bonus no sheet shows, because it is added when the roll is made: <c>attack.weapon.ranged</c>, <c>save.dex</c>, <c>check.skill.stealth</c>.</summary>
        private EventMessage AtRoll(string target, string amount)
        {
            var parts = target.Split('.');
            var (roll, rest) = (parts[0], parts[1..]);
            if (rest.Length > 0 && rest[0] == RollSiteTargets.Entry) return EventMessage.Of($"Tryout.Roll.{roll}.of", amount, rest.Length > 1 ? rest[1] : string.Empty);
            if (rest is [RollSiteTargets.Skill, var skill]) return EventMessage.Of($"Tryout.Roll.{roll}.of", amount, new EventTerm(EventTerm.SkillKind, skill, system.SheetRules?.Skills?.List.FirstOrDefault(s => s.Key == skill)?.Label ?? skill));
            if (rest is [var key] && system.Attributes.FirstOrDefault(a => a.Key == key) is { } attribute)
                return EventMessage.Of($"Tryout.Roll.{roll}.of", amount, new EventTerm(roll == RollSiteTargets.Save ? EventTerm.SaveKind : EventTerm.AttributeKind, key, attribute.Label));
            return rest.Length == 0 ? EventMessage.Of($"Tryout.Roll.{roll}", amount) : EventMessage.Of($"Tryout.Roll.{roll}.only", amount).With(rest.Select(r => EventMessage.Of("Tryout.Roll.Kind." + r)));
        }

        /// <param name="adds">One choice, or everything put on one list.</param>
        private void Adds(IReadOnlyList<FeatureAdd> adds, Dictionary<string, object> sheet, List<EventMessage> does, List<EventMessage> problems)
        {
            var add = adds[0];
            var list = labels.Lists.FirstOrDefault(l => Same(l.Key, add.To));
            if (add.Choice is { } choice)
            {
                does.Add(list == null ? EventMessage.Of("Tryout.Choice", choice.Choose) : EventMessage.Of("Tryout.AddsChoice", choice.Choose, list.Label));
                return;
            }

            if (list == null)
            {
                problems.Add(EventMessage.Of("Tryout.NoList", add.To));
                return;
            }

            var there = new List<string>();
            foreach (var (one, from) in adds.SelectMany(a => a.Entries.Select(e => (e, a))))
            {
                if (Called(list, one, sheet) is not { } called) problems.Add(EventMessage.Of("Tryout.AddFailed", one, list.Label));
                else there.Add(from.Raise > 0 ? $"{called} +{from.Raise}" : from.Rank != null && list.Ranks?.FirstOrDefault(r => Same(r.Key, from.Rank)) is { } rank ? $"{called}: {rank.Label}" : called);
            }

            if (there.Count > 0) does.Add(EventMessage.Of(add.IsFreeCasting ? "Tryout.AddsFree" : "Tryout.Adds", string.Join(", ", there), list.Label));
        }

        /// <summary>What a thing put on a list is called there; null when it did not get there: the library has no such entry, the system no such skill, or the sheet's list lacks it.</summary>
        private string? Called(GrantList list, string one, Dictionary<string, object> sheet)
        {
            if (list.Keys != null)
            {
                var key = words.Lists.First(l => l.Key == list.Key).Keys!.FirstOrDefault(k => Same(k.Key, one) || Same(k.Label, one))?.Key;
                return key == null ? null : list.Keys.FirstOrDefault(k => k.Key == key)?.Label ?? key;
            }

            if (list.EntityType is { } type) return (library.Resolve(type, one) ?? library.Candidates(type).FirstOrDefault(e => Same(e.Name, one)))?.Name;
            return (sheet.GetValueOrDefault(list.Key) as IEnumerable<object>)?.Any(o => Same(o?.ToString() ?? string.Empty, one)) == true ? shown.DisplayValue(one) : null;
        }

        /// <summary>Raises everything the script listens to, and says what it changed: the lines the table logs with it that it does not log without it.</summary>
        private async Task ScriptAsync(Dictionary<string, object> sheet, ActiveFeature feature, IDictionary<string, object> data, string script, List<EventMessage> does, List<EventMessage> problems)
        {
            var check = AbilityScripts.Check(script);
            if (check.Problem is { } unreadable)
            {
                problems.Add(EventMessage.Of("Tryout.ScriptUnreadable", unreadable.Text));
                return;
            }

            var hero = ScriptTrial.Sample(system, name);
            hero.Sheet = sheet;
            var row = data.ToDictionary(p => p.Key, p => p.Value);
            var ability = Text(data, "name") is { Length: > 0 } named && data != entry.Properties ? named : string.Empty;
            foreach (var function in check.Listens)
            {
                var did = false;
                foreach (var happens in Events(function, script, Whole(sheet, SystemDefinition.PrimaryKeyOf(system)) ?? Hurt))
                {
                    var with = await ScriptTrial.RunAsync(system, new AbilityTrial(library, system, entry, ability, script, row), registry, hero, happens);
                    var without = await ScriptTrial.RunAsync(system, new AbilityTrial(library, system, entry, ability, $"export const {function} = () => [];", row), registry, hero, happens);
                    var plain = without.Lines.Select(Line).ToHashSet();
                    var lines = with.Lines.Where(l => !plain.Contains(Line(l))).ToList();
                    foreach (var wrong in lines.Where(ScriptTrialResult.IsProblem).Where(w => problems.All(p => Line(p) != Line(w)))) problems.Add(wrong);
                    lines.RemoveAll(ScriptTrialResult.IsProblem);
                    if (lines.Count == 0 || did) continue;
                    did = true;
                    does.Add(EventMessage.Of("Tryout.On." + function).With(lines));
                }

                if (!did && !problems.Any(ScriptTrialResult.IsProblem)) problems.Add(EventMessage.Of("Tryout.Quiet." + function));
            }

            static string Line(EventMessage line) => line.Key + "\n" + string.Join("\n", line.Args);
        }

        /// <summary>What to do to the character to hear from a script: the kinds of damage and the moments it names, or else any.</summary>
        private IEnumerable<ScriptTrialEvent> Events(string function, string script, int health)
        {
            bool Names(string word) => script.Contains(word, StringComparison.OrdinalIgnoreCase);
            if (function == AbilityScripts.OnDamaged)
            {
                var types = (system.Vitals?.Damage?.Types ?? []).Where(Names).Cast<string?>().DefaultIfEmpty(null).ToList();
                // A scratch, then what brings the character down, then what kills outright.
                return new[] { Hurt, health, 200 }.Distinct().SelectMany(amount => types.Select(type => new ScriptTrialEvent(function, amount, type)));
            }

            if (function != AbilityScripts.OnMoment) return new[] { new ScriptTrialEvent(function, Hurt) };
            var moments = SystemMoments.Of(system).Where(m => !m.OfferOnly).Select(m => m.Key).ToList();
            return (moments.Any(Names) ? moments.Where(Names) : moments).Select(m => new ScriptTrialEvent(function, Moment: m));
        }

        private CampaignRuntime Seat(Dictionary<string, object> sheet, FeatureCounter? full = null)
        {
            var hero = ScriptTrial.Sample(system, name);
            hero.Sheet = new Dictionary<string, object>(sheet);
            ActorSheetSync.ApplySheetToState(hero, system, registry);
            var table = new CampaignRuntime("tryout", null, registry, NullLogger.Instance, system: system) { Resolver = library };
            table.Hydrate(new[] { hero });
            if (full != null) table.GetEntity(Hero)!.Value.Get<ResourcePoolComponent>().Set(full.Key, full.Max);
            return table;
        }

        private static int Left(CampaignRuntime table, string key) => table.GetEntity(Hero)!.Value.Get<ResourcePoolComponent>().Pools.GetValueOrDefault(key);

        private static EventTerm Word(string word) => new(EventTerm.SystemKind, word, word);

        private EventTerm Time(string on) => SystemMoments.Find(system, on) is { IsRest: false } moment ? EventTerm.Moment(moment.Key, moment.Label) : EventTerm.Rest(on);
    }
}
