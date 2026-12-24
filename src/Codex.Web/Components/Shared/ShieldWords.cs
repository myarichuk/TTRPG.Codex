using Codex.Localization;
using Codex.Plugin.Abstractions;
using Codex.Rules;

namespace Codex.Web.Components.Shared;

/// <summary>What the pages say about a shield that can wear out. Its entry comes as the reader's pack names it.</summary>
internal static class ShieldWords
{
    /// <summary>"Shield Block: Steel Shield, takes off 5".</summary>
    public static string Block(Localizer l, SystemDefinition system, ShieldState shield) =>
        l["Combat.ShieldBlock", system.DisplayValue(system.SheetRules!.ArmorClass!.Block!.Label), shield.Item.Entry.Name, shield.Hardness];

    /// <summary>"Steel Shield: 13 of 20 hit points, broken".</summary>
    public static string State(Localizer l, ShieldState shield, string name) =>
        l[shield.Destroyed ? "Combat.ShieldDestroyed" : shield.Broken ? "Combat.ShieldBroken" : "Combat.ShieldState", name, shield.HitPoints, shield.Max];
}
