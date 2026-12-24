using Codex.Localization;

namespace Codex.Web.Services;

/// <summary>The sentence the confirm dialog asks before a prepared encounter starts (the table's picker and the editor's button share it): how many creatures and how many
/// complex hazards join the fight (ENCOUNTER_BUILDER_DESIGN.md 18).</summary>
public static class PreparedConfirm
{
    public static string Text(Localizer text, string name, int creatures, int hazards, bool rolls = true) =>
        !rolls ? text["Combat.Prepared.Confirm.NoInitiative", name, creatures + hazards]
        : hazards <= 0 ? text["Combat.Prepared.Confirm", name, creatures]
        : creatures <= 0 ? text["Combat.Prepared.ConfirmHazards", name, hazards]
        : text["Combat.Prepared.ConfirmBoth", name, creatures, hazards];

    /// <summary>The same question for adding the plan to the fight under way: who joins and rolls, and that the fight keeps its place (ENCOUNTER_BUILDER_DESIGN.md 21).</summary>
    public static string AddText(Localizer text, string name, int creatures, int hazards, bool rolls = true) =>
        !rolls ? text["Combat.Prepared.AddConfirm.NoInitiative", name, creatures + hazards]
        : hazards <= 0 ? text["Combat.Prepared.AddConfirm", name, creatures]
        : creatures <= 0 ? text["Combat.Prepared.AddConfirmHazards", name, hazards]
        : text["Combat.Prepared.AddConfirmBoth", name, creatures, hazards];

    /// <summary>The add's question when some of the plan's cast members already fight: they are not in the count, and the sentence names them (the same words the flash after the add uses).</summary>
    public static string AddText(Localizer text, string name, int creatures, int hazards, IReadOnlyList<string> alreadyIn, bool rolls = true) =>
        alreadyIn.Count == 0 ? AddText(text, name, creatures, hazards, rolls)
        : AddText(text, name, Math.Max(0, creatures - alreadyIn.Count), hazards, rolls) + " " + text["Combat.Prepared.AlreadyIn", string.Join(", ", alreadyIn.Distinct(StringComparer.Ordinal))];
}
