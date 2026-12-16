# Waiving a derived condition, and the reason of a manual condition

## Waive

The GM can set aside a condition the sheet works out from its own numbers (today Encumbered, from carried Bulk). It is generic over whatever `SheetRules.Inventory.Encumbered.Condition` names.

- Storage: sheet key `waived_conditions`, a map of condition name to reason ("" for none). Never written by the rules (`ApplyCarriedConditions` only writes `derived_conditions`). Every write makes a new map, because an undo point holds a shallow copy of the sheet.
- One chokepoint: `SheetConditions.Holding(system, sheet, includeWaived = false)` drops a waived derived condition before the held list and before `implies` is followed. A waived condition brings no modifiers and implies nothing, for every reader. Only the sheet and table chips pass `includeWaived: true`, to draw it marked as waived with its reason.
- A waive covers only the derived source. If the GM also listed the condition by hand, or another condition implies it, it holds as usual.
- Only lifting ends a waive. If the numbers stop bringing the condition, the waive stays stored, and if they bring it again it is still waived.
- Commands: `WaiveConditionCommand`, `LiftWaiveCommand` (GM only, refused and logged otherwise, undoable, logged). A waive re-settles the granted Number fields (`CampaignRuntime.SettleSheet`) so a stored Speed follows.
- With carried weight switched off for the campaign (`RulesOff` carriedWeight), the sheet derives no Encumbered, so a stored waive is invisible and cannot be lifted until tracking is switched back on; it then reappears, still waived. This is intended: nothing is lost, and nothing can be left half-undone.
- A sheet page that was open before the table lifted, undid or removed a waive, reason or listed condition never brings it back when it saves: the save merge treats a table-cleared condition key that the page only carried along unchanged as cleared. A waive the page itself sets is saved as the page's own change. After the page lifts or sets a waive at a live table, it takes the new state into its edit, loaded and baseline copies.
- Off the table the sheet page edits the key in its working sheet and saves it like other edits.

## Reason

An optional line (at most 80 characters, trimmed, one line) given when a condition is added by hand.

- A table status keeps it on the `ActiveEffect` (`Reason`), so removal, expiry and undo clear it with the effect.
- A condition on the sheet (listed or valued) keeps it in sheet key `condition_reasons` (name to reason). It is cleared on removal, on falling to 0 and on a handler removing it; readers show it only for a condition that is held.
- Both keys are reserved: an actor field may not use them.
