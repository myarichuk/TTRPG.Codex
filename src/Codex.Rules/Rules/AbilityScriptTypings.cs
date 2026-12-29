using Codex.Plugin.Abstractions;

namespace Codex.Rules;

/// <summary>
/// What an ability's script is handed and may ask for (docs/ABILITY_SCRIPTS_DESIGN.md), as TypeScript declarations for the script editor: it completes the names
/// and marks a misspelt one. The types are global, so a script says <c>/** @type {OnDamaged} */</c> above a function and needs no import. The system's own
/// conditions, damage types, rests and tracks are listed; text is still taken where a script works a name out.
/// </summary>
public static class AbilityScriptTypings
{
    /// <summary>The type of the function a script exports as <paramref name="function"/>: <c>onDamaged</c> is an <c>OnDamaged</c>.</summary>
    public static string TypeOf(string function) => char.ToUpperInvariant(function[0]) + function[1..];

    public static string For(SystemDefinition system)
    {
        var tracks = system.SheetKinds.SelectMany(k => k.Tracks).Where(t => !t.Key.Contains('{') && t.Holds == null && !t.Display.Equals("slots", StringComparison.OrdinalIgnoreCase)).Select(t => t.Key)
            .Concat(system.Resources.Where(r => r.Key != SystemDefinition.PrimaryKeyOf(system)).Select(r => r.Key));
        var values = system.SheetKinds.SelectMany(k => k.Values).Select(v => v.Key).Concat(system.ActorFields.Where(f => f.Type == FieldType.Number).Select(f => f.Key)).Append("level").Append("armorClass");
        var text = $$"""
            type ConditionName = {{Names(system.Conditions.Concat(system.CampaignConditions.Select(c => c.Name)))}};
            type DamageType = {{Names(system.Vitals?.Damage?.Types)}};
            type TrackKey = {{Names(tracks)}};
            /** A rest by its English name, or another moment of the game. */
            type MomentName = {{Names(SystemMoments.Of(system).Where(m => !m.OfferOnly).Select(m => m.Key))}};

            /** The character as it is now. Changing it changes nothing: return requests instead. */
            interface Sheet {
              /** Hit points and the system's other resources, with their maximums. */
              readonly resources: { {{string.Join(" ", system.Resources.SelectMany(r => new[] { r.Key, system.MaxKeyOf(r.Key) }).Distinct().Select(k => $"readonly {Member(k)}: number;"))}} readonly [key: string]: number };
              /** Worked-out numbers. */
              readonly values: { {{string.Join(" ", values.Distinct().Select(k => $"readonly {Member(k)}: number;"))}} readonly [key: string]: any };
              readonly attributes: { {{string.Join(" ", system.Attributes.Select(a => $"readonly {Member(a.Key)}: number;"))}} readonly [key: string]: number };
              readonly tracks: { readonly [key: string]: any };
              readonly conditions: readonly ConditionName[];
              /** The number of each condition that has one; 0 when it does not hold. */
              readonly conditionValues: { readonly [name: string]: number };
              readonly lists: { readonly [key: string]: any };
              /** The ids of the entries whose features the character has. */
              readonly features: readonly string[];
            }

            interface Context {
              /** This ability. `uses` is null when it has no counter of its own. */
              readonly me: { readonly name: string; readonly uses: number; readonly usesMax: number };
              /** The fight, or null outside one. */
              readonly encounter: { readonly kind: "combat"; readonly round: number; readonly myTurn: boolean } | null;
              /** Rolls one die with the table's dice; the log shows it. */
              d(sides: number): number;
              /** Calls one of the system's own functions. */
              call(name: string, ...args: any[]): number;
            }

            interface DamagedEvent {
              /** What the character really lost. */
              readonly dealt: number;
              /** The damage before resistances and temporary hit points. */
              readonly amount: number;
              /** What temporary hit points took. */
              readonly absorbed: number;
              readonly damageType?: DamageType;
              readonly critical: boolean;
              /** This damage brought the character to 0. */
              readonly wentDown: boolean;
              readonly died: boolean;
              readonly source: string;
              readonly pool: string;
              readonly before: number;
              readonly after: number;
              readonly max: number;
              readonly player: boolean;
              readonly nonlethal?: boolean;
              readonly save?: string;
              readonly location?: string;
            }

            interface HealedEvent {
              readonly healed: number;
              readonly amount: number;
              /** The healing brought the character back from 0. */
              readonly revived: boolean;
              readonly source: string;
              readonly pool: string;
              readonly before: number;
              readonly after: number;
              readonly max: number;
            }

            interface MomentEvent { readonly name: MomentName }
            interface TurnEvent {}
            interface UsedEvent {}

            /** One thing the script asks for. Numbers are whole. */
            type Request =
              /** Spends (-1) or gives back (1) uses of this ability. */
              | { uses: { by: number } }
              | { heal: { amount: number } }
              /** Damage by the usual rules. */
              | { damage: { amount: number; type?: DamageType } }
              | { condition: { add: ConditionName; value?: number; by?: number } | { remove: ConditionName } }
              /** Moves another counter up or down. */
              | { adjust: { track: TrackKey; by: number } }
              /** Sets another counter to a number. */
              | { set: { track: TrackKey; to: number } }
              /** A line for the table to read. */
              | { log: string };

            type OnDamaged = (ev: DamagedEvent, sheet: Sheet, ctx: Context) => Request[];
            type OnHealed = (ev: HealedEvent, sheet: Sheet, ctx: Context) => Request[];
            type OnTurnStart = (ev: TurnEvent, sheet: Sheet, ctx: Context) => Request[];
            type OnTurnEnd = (ev: TurnEvent, sheet: Sheet, ctx: Context) => Request[];
            type OnMoment = (ev: MomentEvent, sheet: Sheet, ctx: Context) => Request[];
            type OnUsed = (ev: UsedEvent, sheet: Sheet, ctx: Context) => Request[];

            """;
        return text.ReplaceLineEndings("\n");
    }

    // The names an editor offers; `string & {}` still takes one that is not listed.
    private static string Names(IEnumerable<string>? names)
    {
        var quoted = (names ?? Array.Empty<string>()).Where(n => !string.IsNullOrEmpty(n)).Distinct(StringComparer.Ordinal).Select(Quote).ToList();
        return quoted.Count == 0 ? "string" : string.Join(" | ", quoted) + " | (string & {})";
    }

    private static string Quote(string text) => System.Text.Json.JsonSerializer.Serialize(text);

    private static string Member(string key) => Quote(key);
}
