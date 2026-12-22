// @ts-check
// Scripted rules of this system: gaining Luck (Playing the Game, "Luck"). Spending it is data (rollSpends in system.yaml). The host hands plain read-only
// data and reads a list of intents back, and its dice are the only dice (ctx.d). codex.d.ts beside this file is written by Codex.SystemCheck --types.
/** @typedef {import("./codex").Event} Event */
/** @typedef {import("./codex").Sheet} Sheet */
/** @typedef {import("./codex").Context} Context */
/** @typedef {import("./codex").Intent} Intent */

// The most Luck a character holds.
const MOST = 5;

// The talents that give Luck to a character who starts a turn under one of these conditions.
/** @type {Record<string, string[]>} */
const FORTITUDE = {
  "mental-fortitude": ["Charmed", "Frightened", "Paralyzed", "Stunned"],
  "physical-fortitude": ["Blinded", "Deafened", "Restrained", "Poisoned"]
};

// Luck gained. One who already holds 5 rolls a d4 and has that much instead (Touch of Luck: 1d4 + 1).
/** @param {Sheet} sheet @param {Context} ctx @param {number} by @returns {Intent[]} */
function gain(sheet, ctx, by) {
  const held = sheet.tracks.luck ?? 0;
  if (held < MOST) return [{ set: { track: "luck", to: Math.min(MOST, held + by) } }];
  return [{ set: { track: "luck", to: ctx.d(4) + (sheet.features.includes("touch-of-luck") ? 1 : 0) } }];
}

// A failed attack or save gives 1 Luck, once per turn; 2 with Touch of Luck. An ability check gives none. The table takes the Luck back when the
// roll is then spent on, and raises this again for the new result.
/** @param {Event} ev @param {Sheet} sheet @param {Context} ctx @returns {Intent[]} */
export function onRolled(ev, sheet, ctx) {
  if (sheet.kind !== "character" || ev.passed !== false || ev.changedThisTurn || !["attack", "save", "deathSave"].includes(ev.kind)) return [];
  return gain(sheet, ctx, sheet.features.includes("touch-of-luck") ? 2 : 1);
}

// Mental Fortitude and Physical Fortitude: 1 Luck each.
/** @param {Event} ev @param {Sheet} sheet @param {Context} ctx @returns {Intent[]} */
export function onTurnStart(ev, sheet, ctx) {
  if (sheet.kind !== "character") return [];
  const due = Object.entries(FORTITUDE).filter(([talent, conditions]) => sheet.features.includes(talent) && conditions.some(c => sheet.conditions.some(held => held === c)));
  return due.length === 0 ? [] : gain(sheet, ctx, due.length);
}

// The Gain Luck button: a failed roll the table was given no number for, or a reward from the GM.
/** @param {Event} ev @param {Sheet} sheet @param {Context} ctx @returns {Intent[]} */
export function onGainLuck(ev, sheet, ctx) {
  return gain(sheet, ctx, 1);
}
