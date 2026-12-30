namespace Codex.ContentImport;

using Row = (int? Level, string Name, string? Description);

/// <summary>
/// Rows of stat blocks the pinned upstream JSON gets wrong: two creatures lost their bonus action, and one legendary action was cut in two.
/// <see cref="Srd5eImporter"/> puts them right by the 2024 SRD.
/// </summary>
internal static class MonsterFixes
{
    public static void BonusActions(string id, List<Row> rows)
    {
        if (rows.Count > 0) return;
        if (id == "pirate-captain")
            rows.Add((null, "Captain's Charm", "Wisdom Saving Throw: DC 14, one creature the pirate can see within 30 feet. Failure: The target has the Charmed condition until the start of the pirate's next turn."));
        else if (id == "unicorn")
            rows.Add((null, "Unicorn's Blessing (3/day)", "The unicorn touches another creature with its horn and casts Cure Wounds or Lesser Restoration on that creature, using the same spellcasting ability as Spellcasting."));
    }

    public static void LegendaryActions(string id, List<Row> rows)
    {
        // "Mind Spike (level 5 version)" broke over a line, and its end became an action of its own; the adult dragon's level filled the hole.
        if (id != "ancient-copper-dragon" || rows.RemoveAll(r => r.Name == "Spike (level 5 version)") == 0) return;
        var jolt = rows.FindIndex(r => r.Name == "Mind Jolt");
        rows[jolt] = rows[jolt] with { Description = rows[jolt].Description!.Replace("(level 4 version)", "(level 5 version)") };
    }
}
