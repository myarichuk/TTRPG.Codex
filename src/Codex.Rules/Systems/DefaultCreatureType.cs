using System;
using System.Collections.Generic;
using System.Linq;
using Codex.Plugin.Abstractions;

namespace Codex.Rules.Systems;

/// <summary>
/// The creature type a system gets when it declares none (no <c>entityTypes</c> entry with <c>actorBlueprint: true</c>), so homebrew creatures, the Bestiary,
/// prepared encounters and the world builder work in every game. It asks for what any game can say about an enemy in words, the system's own attributes and
/// its primary resource; a system that wants more declares its own type, and this one is then never made.
/// </summary>
public static class DefaultCreatureType
{
    private const string Threat = "threat", Wants = "wants", Moves = "moves", Weakness = "weakness", HitPoints = "hitPoints";

    // Key -> label and help, as they are written in English and in the languages the app ships.
    private static readonly (string Key, FieldType Type, string Label, string Help)[] Words =
    {
        (Threat, FieldType.Text, "Threat", "How dangerous it is, in the game's own terms."),
        (Wants, FieldType.Text, "Wants", "What it is after, and what it will not risk."),
        (Moves, FieldType.Collection, "Moves", "One row for each thing it does in a scene: a name and what happens."),
        (Weakness, FieldType.Text, "Weakness", "What works well against it.")
    };

    private static readonly Dictionary<string, (string Label, string Plural, Dictionary<string, (string Label, string Help)> Fields)> Translated = new()
    {
        ["ru"] = ("Существо", "Существа", new()
        {
            [Threat] = ("Угроза", "Насколько оно опасно, в понятиях самой игры."),
            [Wants] = ("Чего хочет", "Чего оно добивается и чем не станет рисковать."),
            [Moves] = ("Приёмы", "По строке на каждое действие в сцене: название и что происходит."),
            [Weakness] = ("Слабое место", "Что хорошо против него работает.")
        }),
        ["he"] = ("יצור", "יצורים", new()
        {
            [Threat] = ("איום", "עד כמה הוא מסוכן, במונחים של המשחק עצמו."),
            [Wants] = ("מה הוא רוצה", "מה הוא מחפש, ומה לא יסכן."),
            [Moves] = ("מהלכים", "שורה לכל דבר שהוא עושה בסצנה: שם ומה קורה."),
            [Weakness] = ("נקודת תורפה", "מה עובד היטב נגדו.")
        })
    };

    /// <summary>Adds the type to a system that has no creature type of its own.</summary>
    public static void AddTo(SystemDefinition system)
    {
        if (system.EntityTypes.Any(t => t.ActorBlueprint)) return;
        // The key must be free: a system may use "creature" for something that is no stat block.
        if (new[] { "creature", "foe", "enemy" }.FirstOrDefault(k => system.FindType(k) == null) is not { } key) return;

        var type = new ContentTypeDefinition
        {
            Type = key, Label = "Creature", PluralLabel = "Creatures", ActorBlueprint = true, PlayerFacing = false, HitPointsProperty = HitPoints,
            SummaryFields = new() { Threat },
            AttributeProperties = system.Attributes.ToDictionary(a => a.Key, a => a.Key),
            Fields = Words.Select(w => new FieldDefinition(w.Key, w.Label, w.Type, description: w.Help)).ToList()
        };
        if (system.PrimaryResource is { } primary)
        {
            type.Fields.Add(new FieldDefinition(HitPoints, string.IsNullOrWhiteSpace(primary.Label) ? primary.Key : primary.Label, FieldType.Number));
        }

        type.Fields.AddRange(system.Attributes.Select(a => new FieldDefinition(a.Key, string.IsNullOrWhiteSpace(a.Label) ? a.Key : a.Label, FieldType.Number) { Min = a.Min, Max = a.Max }));
        system.EntityTypes.Add(type);
    }

    // The help of its first field is this class's own sentence, which no system's own type has.
    private static bool IsDefault(ContentTypeDefinition type) => type is { ActorBlueprint: true, Fields: [{ Key: Threat } first, ..] } && first.Description == Words[0].Help;

    /// <summary>Words the added type in the languages the system has a translation for; its attributes and resource take the system's own words for them.</summary>
    public static void Translate(SystemDefinition system)
    {
        if (system.EntityTypes.FirstOrDefault(IsDefault) is not { } type) return;
        foreach (var (locale, words) in Translated)
        {
            if (!system.Translations.TryGetValue(locale, out var translation) || translation.EntityTypes.ContainsKey(type.Type)) continue;
            var fields = words.Fields.ToDictionary(f => f.Key, f => new LabelTranslation { Label = f.Value.Label, Description = f.Value.Help });
            foreach (var attribute in system.Attributes)
            {
                if (translation.Attributes.TryGetValue(attribute.Key, out var shown)) fields.TryAdd(attribute.Key, new LabelTranslation { Label = shown.Label });
            }

            if (system.PrimaryResource is { } primary && translation.Resources.TryGetValue(primary.Key, out var pool)) fields.TryAdd(HitPoints, new LabelTranslation { Label = pool.Label });
            translation.EntityTypes[type.Type] = new TypeTranslation { Label = words.Label, PluralLabel = words.Plural, Fields = fields };
        }
    }
}
