// re-exports of the pure formatting used by the components, plus the mode ordering of legends
export { modeColor, modeLabel, purposeLabel, cap, fmtInt, fmtPct, fmtNum, fmtDelta, fmtDeltaPct, fmtMs, fmtBytes, typeLabel, shortName, MODES, DEFAULT_MODES, PURPOSE_GROUPS, TYPOLOGIES, SLICE_LABELS, sliceRangeLabel } from "../lib/format.js";
import { MODES } from "../lib/format.js";

export function modeLabelOrder(names) {
  return [...names].sort((a, b) => MODES.indexOf(a) - MODES.indexOf(b));
}
