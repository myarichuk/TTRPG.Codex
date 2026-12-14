using Codex.Plugin.Abstractions;

namespace Codex.Rules;

public sealed partial class SheetRuleEngine
{
    // ---- Archetypes: a dedication feat, the archetype's other feats, and the rule that one is finished before the next (sheetRules.archetypes) ----

    /// <summary>The key of the warning for a feat of an archetype whose dedication feat the character does not hold.</summary>
    public const string ArchetypeNeedsDedicationKey = "Actor.Rule.ArchetypeNeedsDedication";

    /// <summary>The key of the warning for the dedication feat of an archetype of the class the character already is.</summary>
    public const string ArchetypeOwnClassKey = "Actor.Rule.ArchetypeOwnClass";

    /// <summary>The key of the warning for a dedication that is not finished while the character holds another one.</summary>
    public const string ArchetypeFinishKey = "Actor.Rule.ArchetypeFinish";

    /// <summary>Warns for the archetype feats a character holds against the archetype rules, and takes the feats the rules refuse out of what the lists offer. The feats a character has are the picks of the rules' list and of the lists
    /// that narrow it, one for each feat, and one for each copy of a repeatable feat; a granted pick counts as any other. Three rules, all of them warnings: a feat of an archetype needs the archetype's dedication feat; the dedication of
    /// the archetype of the character's own class is not for them; and a character that holds N dedications has finished at least N - 1 of them (<see cref="ArchetypeRules.CompleteAfter"/> other feats of the archetype each).
    /// The N - 1 is how the rule reads without the order the feats were taken in, which the sheet does not store: a character with two dedications may have finished either, so it asks for both only while neither is.</summary>
    private void EvaluateArchetypes(IReadOnlyDictionary<string, object> sheet, SheetEvaluation result)
    {
        if (Rules?.Archetypes is not { } rules || string.IsNullOrWhiteSpace(rules.DedicationTrait)) return;
        var root = Rules.Lists.FirstOrDefault(l => l.Key.Equals(rules.List, StringComparison.OrdinalIgnoreCase));
        var archetypeType = root == null ? null : system.FindType(root.TargetEntityType)?.Fields.FirstOrDefault(f => f.Key == rules.Field)?.TargetEntityType;
        if (root == null || string.IsNullOrEmpty(archetypeType)) return;
        var lists = Rules.Lists.Where(l => FamilyOf(l).Equals(root.Key, StringComparison.OrdinalIgnoreCase)).ToList();

        string? ArchetypeOf(ContentEntry entry) => CandidateValue(entry, rules.Field)?.ToString() is { Length: > 0 } id ? id : null;
        bool IsDedication(ContentEntry entry) => NamesIn(CandidateValue(entry, rules.TraitsProperty)).Any(n => n.Equals(rules.DedicationTrait, StringComparison.OrdinalIgnoreCase));

        // What the character holds: one feat for each pick, but every copy of a repeatable one.
        var held = new List<(ListRule List, ContentEntry Entry, int Copies)>();
        foreach (var group in lists.SelectMany(l => (result.ListPicks.GetValueOrDefault(l.Key) ?? Array.Empty<SheetPick>()).Select(p => (List: l, p.Entry))).GroupBy(x => x.Entry.Id, StringComparer.OrdinalIgnoreCase))
        {
            var first = group.First();
            held.Add((first.List, first.Entry, lists.Any(l => IsRepeatable(l, first.Entry)) ? group.Count() : 1));
        }

        var dedications = held.Where(h => ArchetypeOf(h.Entry) != null && IsDedication(h.Entry)).GroupBy(h => ArchetypeOf(h.Entry)!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var others = held.Where(h => ArchetypeOf(h.Entry) != null && !IsDedication(h.Entry)).GroupBy(h => ArchetypeOf(h.Entry)!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Sum(h => h.Copies), StringComparer.OrdinalIgnoreCase);
        bool Finished(string archetype) => others.GetValueOrDefault(archetype) >= rules.CompleteAfter;

        // The character's class (and the classes of a multiclass sheet): the dedication of the archetype that trains one of them is no use to the character.
        var classes = new HashSet<string>(result.Classes.Select(c => c.Id), StringComparer.OrdinalIgnoreCase);
        if (YamlValues.GetString(sheet, rules.CharacterClassField) is { Length: > 0 } ownClass) classes.Add(ownClass);
        var classType = system.ActorFields.FirstOrDefault(f => f.Key == rules.CharacterClassField)?.TargetEntityType;
        string? ClassOf(string archetype) => resolver.Resolve(archetypeType, archetype) is { } entry && CandidateValue(entry, rules.ClassProperty)?.ToString() is { Length: > 0 } id ? id : null;
        bool OfOwnClass(string archetype) => ClassOf(archetype) is { } id && classes.Contains(id);

        // The warnings, in the order of the lists' picks.
        Dictionary<string, ContentEntry>? dedicationOf = null;
        foreach (var (list, entry, _) in held)
        {
            if (ArchetypeOf(entry) is not { } archetype) continue;
            if (IsDedication(entry))
            {
                if (OfOwnClass(archetype))
                {
                    var id = ClassOf(archetype)!;
                    // The class entry as the argument, so the page words it in the reader's language; its id when the library has no such entry.
                    var cls = classType == null ? null : resolver.Resolve(classType, id);
                    result.Warnings.Add(new RuleViolation(list.Key, $"{entry.Name}: not for your own class ({cls?.Name ?? id}).", ArchetypeOwnClassKey, new object?[] { entry, (object?)cls ?? id }));
                }

                continue;
            }

            if (dedications.ContainsKey(archetype)) continue;
            // The archetype's dedication feat, named in the warning: found among the entries only now that a warning needs it.
            dedicationOf ??= resolver.Candidates(root.TargetEntityType).Where(c => ArchetypeOf(c) != null && IsDedication(c))
                .GroupBy(c => ArchetypeOf(c)!, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            if (dedicationOf.TryGetValue(archetype, out var needed))
            {
                result.Warnings.Add(new RuleViolation(list.Key, $"{entry.Name} needs {needed.Name}.", ArchetypeNeedsDedicationKey, new object?[] { entry, needed }));
            }
        }

        // N dedications held, N - 1 of them finished at least: the one still open is the newest. Fewer, and each open one is named.
        if (dedications.Count > 1 && dedications.Keys.Count(Finished) < dedications.Count - 1)
        {
            foreach (var (archetype, (list, entry, _)) in dedications.Where(d => !Finished(d.Key)))
            {
                var left = rules.CompleteAfter - others.GetValueOrDefault(archetype);
                result.Warnings.Add(new RuleViolation(list.Key, $"Finish {entry.Name} ({left} more {(left == 1 ? "feat" : "feats")} of its archetype) before another dedication.", ArchetypeFinishKey, new object?[] { entry, left }));
            }
        }

        // What the lists offer: no feat of an archetype whose dedication is not held, no dedication of the character's own class, and no further dedication while a dedication held is not finished.
        var open = dedications.Keys.Any(a => !Finished(a));
        foreach (var list in lists)
        {
            if (!result.ListOptions.TryGetValue(list.Key, out var options)) continue;
            result.ListOptions[list.Key] = options.Where(c =>
                ArchetypeOf(c) is not { } archetype || (IsDedication(c) ? !open && !OfOwnClass(archetype) : dedications.ContainsKey(archetype))).ToList();
        }
    }
}
