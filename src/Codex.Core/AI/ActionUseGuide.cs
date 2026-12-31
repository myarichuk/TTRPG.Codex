using System.Text;
using Codex.Plugin.Abstractions;
using Codex.Rules;

namespace Codex.Core.AI;

/// <summary>
/// What a writer of entries (a model homebrewing a spell or a weapon) is told about making an entry roll something on the sheet:
/// the <c>use</c> property (<see cref="ActionSource.Property"/>) the system's <see cref="SheetRules.Actions"/> read, with the
/// system's own attribute and damage type names. Every name comes from the system; nothing here is any game's word.
/// </summary>
public static class ActionUseGuide
{
    /// <summary>The action sources that read entries of <paramref name="entityType"/>: a pick list of that type, or the inventory
    /// when items may be of it.</summary>
    public static IReadOnlyList<ActionSource> SourcesFor(SystemDefinition system, string entityType)
    {
        if (system.SheetRules is not { Actions.Count: > 0 } rules) return Array.Empty<ActionSource>();
        return rules.Actions.Where(source =>
                source.Lists.Any(key => string.Equals(rules.Lists.FirstOrDefault(l => l.Key == key)?.TargetEntityType, entityType, StringComparison.OrdinalIgnoreCase))
                || (source.Inventory != null && rules.Inventory?.Types.Contains(entityType, StringComparer.OrdinalIgnoreCase) == true))
            .ToList();
    }

    /// <summary>The guide for entries of <paramref name="entityType"/>, or null when no action of the system reads them.</summary>
    public static string? For(SystemDefinition system, string entityType)
    {
        var sources = SourcesFor(system, entityType);
        if (sources.Count == 0) return null;

        var property = sources[0].Property;
        var attributes = system.Attributes.Select(a => string.IsNullOrWhiteSpace(a.Label) || a.Label == a.Key ? a.Key : $"{a.Key} ({a.Label})").ToList();
        var damageTypes = system.Vitals?.Damage?.Types ?? new List<string>();
        // A source with a defense reads the attack or the save from the entry's own words (a spell's defense), not from the map.
        var attacks = sources.Any(s => s.AttackBonus != null && s.Defense == null);
        var saves = sources.Any(s => s.SaveDc != null && s.Defense == null);
        var defense = sources.Select(s => s.Defense).FirstOrDefault(d => d != null);
        var abilities = sources.Any(s => new[] { s.AttackBonus, s.DamageBonus, s.AbilityBonus }.Any(f => f != null && f.Contains("abilityMod", StringComparison.Ordinal)));
        var addAbility = sources.Any(s => s.AbilityBonus != null);
        var spends = sources.Any(s => s.Spends.Count > 0 && s.LevelProperty != null);
        var scaleBy = sources.Select(s => s.ScaleBy).FirstOrDefault(k => k != null) ?? system.FieldRoles.Level;

        var sb = new StringBuilder();
        sb.AppendLine($"What it rolls on the sheet. Put it under the property \"{property}\", a map of the keys below; the sheet adds the character's own numbers " +
                      "when it is used, so state only the entry's own dice and kinds. " +
                      $"Leave \"{property}\" out when the entry rolls nothing and puts no condition on anyone, and write only dice that its text states.");
        if (attacks) sb.AppendLine("- \"attack\": \"melee\" or \"ranged\" when it starts with an attack roll.");
        if (abilities && attributes.Count > 0) sb.AppendLine($"- \"abilities\": [attribute keys] the attack or the damage may use; the best one counts. Attributes: {string.Join(", ", attributes)}.");
        if (saves && attributes.Count > 0) sb.AppendLine($"- \"save\": the attribute of the saving throw it asks for. Attributes: {string.Join(", ", attributes)}.");
        if (saves || defense?.Saves.Count > 0) sb.AppendLine("- \"onSave\": what a passed save does to the damage: \"half\" or \"none\". Always say it with a save that deals damage; without it a passed save takes all of it.");
        sb.AppendLine("- \"damage\": its dice, \"8d6\" or \"1d4+1\" (a plain number for a fixed amount)." +
                      (damageTypes.Count > 0 ? $" \"damageType\": {string.Join(", ", damageTypes)}." : " \"damageType\": its kind.") +
                      " \"heals\": true when the dice heal instead.");
        if (addAbility) sb.AppendLine("- \"addAbility\": true when the dice add the casting ability's modifier.");
        if (sources.Any(s => s.Inventory != null)) sb.AppendLine("- \"bonus\": 1 for an item that adds that number to both its attack rolls and its damage (a +1 sword); never write it into the dice as well.");
        if (spends) sb.AppendLine("- \"perSlot\": dice added for each slot level above the entry's own, \"1d6\"; \"slotStep\": 2 when it grows only every second level.");
        if (LastingDamage.ConditionOf(system) is { } lasting) sb.AppendLine($"- \"lasting\": {{\"damage\": \"1d6\", \"type\": \"{damageTypes.FirstOrDefault()}\"}}: damage it leaves on the target each turn ({lasting}), beside \"damage\", never added into it.");
        if (system.Conditions.Count > 0) sb.AppendLine("- \"conditions\": [..]: the conditions a hit or a failed save puts on the target, dice or none; the game master confirms who gets them. " + FeatureGrantGuide.ConditionRows(system));
        if (scaleBy != null) sb.AppendLine($"- \"atLevels\": {{\"5\": \"2d10\"}}: the dice from that value of \"{scaleBy}\" on, in place of \"damage\".");
        if (attacks && scaleBy != null) sb.AppendLine($"- \"timesAtLevels\": {{\"5\": 2}}: how many separate attacks one use makes from that value of \"{scaleBy}\" on, each with the same dice.");
        sb.AppendLine("- \"alternatives\": {\"two-handed\": \"1d10\"}: other dice it may roll, by name.");

        if (defense != null)
        {
            sb.AppendLine($"The entry's own \"{defense.Property}\" property, not \"{property}\", says what it is made against: {string.Join(" or ", defense.Attack.Select(w => $"\"{w}\""))} for an attack roll, " +
                          $"or the save: {string.Join(", ", defense.Saves.Keys.Select(w => $"\"{w}\""))}. Without it the entry rolls its dice and asks for neither.");
        }

        foreach (var source in sources.Where(s => s.LevelProperty != null))
        {
            sb.AppendLine($"The entry's own \"{source.LevelProperty}\" property, not \"{property}\", holds its level{(source.Spends.Count > 0 ? ", which decides the slot it spends" : "")}.");
            break;
        }

        foreach (var source in sources.Where(s => s.Tag != null))
        {
            sb.AppendLine($"An item is offered for {source.Label.ToLowerInvariant()} only when its tags include \"{source.Tag}\" and it has \"{property}\".");
            break;
        }

        sb.Append("Example: ").Append(Example(sources, system.Attributes.Select(a => a.Key).ToList(), damageTypes));
        return sb.ToString().TrimEnd();
    }

    /// <summary>The properties a model's entry of <paramref name="entityType"/> may carry beyond the type's fields so the sheet
    /// can use it: what the actions read (<c>use</c>), and where the whole entry is a feature, its grants.</summary>
    public static IReadOnlyList<FieldSpec> Extras(SystemDefinition system, string entityType)
    {
        var specs = new List<FieldSpec>();
        var declared = system.FindType(entityType)?.Fields.Select(f => f.Key).ToHashSet(StringComparer.OrdinalIgnoreCase) ?? new HashSet<string>();
        void Add(string key, string label, string hint, IReadOnlyList<string>? options = null, string? needsTag = null)
        {
            if (declared.Contains(key) || specs.Any(s => s.Key == key)) return;
            specs.Add(new FieldSpec(key, label, options == null ? "Structured" : "Dropdown", options, null, null, hint, NeedsTag: needsTag));
        }

        var sources = SourcesFor(system, entityType);
        foreach (var source in sources)
        {
            Add(source.Property, "Rolls", "what it rolls; see the guide below", needsTag: sources.Where(s => s.Property == source.Property).All(s => s.Tag != null) ? source.Tag : null);
        }

        if (FeatureGrantVocabulary.For(system)?.CarrierFor(entityType) is { WholeEntry: true })
        {
            Add("modifiers", "Modifiers", "what it changes on the sheet; see the guide below");
            Add("adds", "Adds", "entries it adds to a list; see the guide below");
            Add("uses", "Uses", "its counter of uses; see the guide below");
            Add("spends", "Spends", "the pool a use is paid from; see the guide below");
            Add("imposes", "Imposes", "the conditions a use puts on its target; see the guide below");
            if (system.SheetRules!.ActionCosts.Count > 0) Add("takes", "Takes", "what a use costs of a turn; see the guide below", system.SheetRules.ActionCosts);
        }

        return specs;
    }

    private static string Example(IReadOnlyList<ActionSource> sources, List<string> attributes, IReadOnlyList<string> damageTypes)
    {
        var property = sources[0].Property;
        string Kind(int index) => damageTypes.Count == 0 ? "" : $", \"damageType\": \"{damageTypes[Math.Min(index, damageTypes.Count - 1)]}\"";
        string Attr(int index) => attributes.Count == 0 ? "" : attributes[Math.Min(index, attributes.Count - 1)];

        var spell = sources.FirstOrDefault(s => s.Spends.Count > 0 && s.LevelProperty != null) ?? sources.FirstOrDefault(s => s.Lists.Count > 0);
        if (spell != null && attributes.Count > 0 && spell.SaveDc != null)
        {
            var perSlot = spell.Spends.Count > 0 ? ", \"perSlot\": \"1d6\"" : "";
            var dealt = $"\"damage\": \"8d6\"{Kind(0)}, \"onSave\": \"half\"{perSlot}}}";
            return spell.Defense is { Saves.Count: > 0 } defense
                ? $"\"{defense.Property}\": \"{defense.Saves.Keys.First()}\", \"{property}\": {{{dealt}, a spell that deals 8d6 to those who fail a {defense.Saves.Keys.First()} save and half of it to the rest."
                : $"\"{property}\": {{\"save\": \"{Attr(1)}\", {dealt}, a spell that deals 8d6 to those who fail a {Attr(1)} save and half of it to the rest.";
        }

        if (attributes.Count > 0 && sources.Any(s => s.AttackBonus != null))
            return $"\"{property}\": {{\"attack\": \"melee\", \"abilities\": [\"{Attr(0)}\"], \"damage\": \"1d8\"{Kind(1)}}}, a melee weapon that rolls 1d8.";
        return $"\"{property}\": {{\"damage\": \"1d8\"{Kind(0)}}}.";
    }
}
