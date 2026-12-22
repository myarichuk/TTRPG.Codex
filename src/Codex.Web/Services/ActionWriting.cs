using Codex.Core.AI;
using Codex.Rules;
using Codex.Rules.Systems;

namespace Codex.Web.Services;

/// <summary>What the model is asked for when it fills in the action builder, and how its answer goes into the draft. It never writes an attack bonus or a
/// save DC: those follow from the creature's scores, and the builder works them out.</summary>
public static class ActionWriting
{
    public const string Guide =
        "Set only the fields the action needs. Damage is dice alone (\"2d6\", \"8d6\"), without the ability modifier. " +
        "An action that strikes is an attack; one that sweeps an area or works on the target's body or mind is a save; anything with neither roll is other. " +
        "Keep the damage close to what the creature's other actions deal, and give a stronger action a limit. " +
        "The effect says what else happens, in one or two short sentences of stat block wording, and never repeats the damage, the DC or the range.";

    public static IReadOnlyList<FieldSpec> Fields(IReadOnlyList<string> attributes) => new FieldSpec[]
    {
        new("kind", "Kind", "Dropdown", new[] { "attack", "save", "other" }, null, null),
        new("ability", "Ability the creature uses for it", "Dropdown", attributes, null, null),
        new("ranged", "Ranged attack", "Boolean", null, null, null),
        new("distance", "Reach or range in feet", "Text", null, null, null, "digits only, such as 5, 60 or 80/320"),
        new("saveWith", "Ability the target saves with", "Dropdown", attributes, null, null),
        new("area", "Who saves", "Text", null, null, null, "such as: each creature in a 30-foot Cone"),
        new("half", "Half damage on a successful save", "Boolean", null, null, null),
        new("damage", "Damage dice", "Text", null, null, null),
        new("damageType", "Damage type", "Dropdown", ActionDraft.DamageTypes, null, null),
        new("extraDamage", "Second damage dice, of another type", "Text", null, null, null),
        new("extraType", "Second damage type", "Dropdown", ActionDraft.DamageTypes, null, null),
        new("effect", "Effect", "LongText", null, null, null),
        new("limit", "How often", "Dropdown", ActionDraft.Limits.Where(l => l.Length > 0).ToList(), null, null, "leave out for any time")
    };

    /// <summary>The draft the model's answer makes, and the ability it named. Dice that are not dice are left out, so the GM sees an empty box.</summary>
    public static (ActionDraft Draft, string? Ability) Read(DraftEntry written)
    {
        var values = written.Properties;
        string Text(string key) => YamlValues.GetString(values, key)?.Trim() ?? string.Empty;
        string Dice(string key) => ActionDraft.IsDice(Text(key)) ? Text(key) : string.Empty;
        bool? Flag(string key) => values.GetValueOrDefault(key) as bool?;
        var draft = new ActionDraft
        {
            Name = written.Name,
            Kind = Text("kind").ToLowerInvariant() switch { "attack" => ActionKind.Attack, "save" => ActionKind.Save, _ => ActionKind.Other },
            Ranged = Flag("ranged") ?? false,
            Area = Text("area"),
            Half = Flag("half") ?? true,
            Damage = Dice("damage"),
            ExtraDamage = Dice("extraDamage"),
            Effect = Text("effect") is { Length: > 0 } effect ? effect : written.Description ?? string.Empty,
            Limit = ActionDraft.Limits.FirstOrDefault(l => l.Equals(Text("limit"), StringComparison.OrdinalIgnoreCase)) ?? string.Empty
        };
        if (Text("distance") is { Length: > 0 } distance) draft.Distance = distance;
        if (Text("damageType") is { Length: > 0 } type) draft.DamageType = type;
        if (Text("extraType") is { Length: > 0 } extra) draft.ExtraType = extra;
        if (Text("saveWith") is { Length: > 0 } save) draft.SaveWith = save;
        return (draft, Text("ability") is { Length: > 0 } ability ? ability : null);
    }
}
