// codex.d.ts for bfrd (Black Flag Reference Document (1.2)), written by Codex.SystemCheck --types. Regenerate it when system.yaml changes.
// What a script beside system.yaml is handed and may return. Everything is plain data, made afresh for each call:
// changing it changes nothing. A script keeps no state between calls, and rolls only through ctx.d.

export type AttributeKey = "str" | "dex" | "con" | "int" | "wis" | "cha";
export type TrackKey = "luck" | (string & {});
export type ValueKey = string;
export type ConditionName = "Blinded" | "Charmed" | "Deafened" | "Exhaustion" | "Frightened" | "Grappled" | "Incapacitated" | "Invisible" | "Paralyzed" | "Petrified" | "Poisoned" | "Prone" | "Restrained" | "Stunned" | "Surprised" | "Unconscious";
export type FunctionName = never;
export type RollKey = "check";
export type EventType = "rolled" | "turnStart" | "gainLuck";
export type Plain = number | string | boolean | null;


/** The sheet an event is on. */
export interface Sheet {
  readonly kind: string | null;
  readonly attributes: { readonly [key in AttributeKey]: number };
  /** Every value of the sheet kind; a keyed list's entries as "list.key". */
  readonly values: { readonly [key in ValueKey]?: number | string };
  /** Each track's current number; a slot track's is what its slots hold. */
  readonly tracks: {
    readonly luck: number;
    readonly [key: string]: number | undefined;
  };
  readonly lists: {
  };
  /** The conditions that hold, those the tracks' thresholds bring included. */
  readonly conditions: readonly ConditionName[];
  /** Each valued condition's number by name; 0 when it does not hold. */
  readonly conditionValues: { readonly [key in "Exhaustion"]?: number };
  /** Each of the system's resources and its maximum, by key, as numbers (0 when the sheet has none). */
  readonly resources: { readonly [key in "HP" | "HP_Max" | "TempHP" | "TempHP_Max"]?: number };
  /** The ids of the entries whose features the sheet has (its class, talents and the like). */
  readonly features: readonly string[];
}

/** An event's fields, as the table or the GM gave them: numbers, text, flags, and lists and maps of them. What
 * fields an event has is the system's to say, so they are not typed here. */
export interface Event { readonly [field: string]: any }

export interface Context {
  /** Calls one of the system's named functions, formula or script. */
  call(name: FunctionName, ...args: Plain[]): number;
  /** Rolls one die through the table, which logs the face. Math.random is not available. */
  d(sides: number): number;
}

/** What a handler returns: intents, applied in order. actor names another actor's sheet; none is this one. */
export type Intent =
  | { adjust: { track: TrackKey; by: number; actor?: string } }
  | { set: { track: TrackKey; to: number; actor?: string } }
  | { mark: { track: TrackKey; by?: number; level?: number; text?: string; actor?: string } }
  | { clear: { track: TrackKey; by?: number; level?: number; text?: string; actor?: string } }
  /** A valued condition: add with value sets it, add with by raises or lowers it, remove sets it to 0 (always within 0 and its maximum). */
  | { condition: { add: ConditionName; value?: number; by?: number; actor?: string } | { remove: ConditionName; actor?: string } }
  | { set: { list: never; key: string; field: string; to: Plain; actor?: string } }
  | { adjust: { list: never; key: string; field: string; by: number; actor?: string } }
  | { roll: { definition: RollKey; actor?: string; [input: string]: unknown } }
  | { ask: { who: "gm" | "player"; choices: string[] } }
  | { log: { key: string; args?: Plain[] } }
  /** The creature dies: its dead condition, and what it held and the effects counted on its turns end. */
  | { kill: { actor?: string; condition?: ConditionName } }
  /** Every effect the creature holds up by concentrating ends, on whichever creature carries it. */
  | { endConcentration: { actor?: string } }
  /** A tally the table keeps beside the sheet (death saves). */
  | { counter: { key: string; to: number; actor?: string } | { key: string; by: number; actor?: string } | { key: string; clear: true; actor?: string } }
  /** The creature takes its place in the initiative order directly before whoever is acting now (a knock-out). Nothing happens when it is the one acting or is not in the order. */
  | { initiative: { before: "current"; actor?: string } }
  /** What this handler did to the creature may be taken in place of: the named moment (a declared moment of scope offer) is a button on its table card while this is its last change. */
  | { offer: { moment: string } }
  ;

/** A function's result: a number, or one with its working. */
export type Value = number | { value: number; parts?: [label: string, amount: number][] };
export type ScriptFunction = (...args: Plain[]) => Value;
/** An event handler: what it returns is applied in order; nothing it changes on its arguments is kept. */
export type Handler = (ev: Event, sheet: Sheet, ctx: Context) => Intent[];

// The exports system.yaml names:
//   rules.js#onRolled: the rolled handler (Handler)
//   rules.js#onTurnStart: the turnStart handler (Handler)
//   rules.js#onGainLuck: the gainLuck handler (Handler)
