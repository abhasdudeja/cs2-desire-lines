// Pure logic of the World tab (in-world OD arcs): the two queries the C# side runs for the current panel view, and the status texts. No DOM, no React, no game.
import { toQuery } from "./filters.js";
import { clampInt } from "./format.js";

export const WORLD_GROUP = "CS2OdWorld";
export const MAX_ARCS = 150; // the C# side never draws more (OdWorldLimits.HardCapCurves)

export const WIDTH_STEPS = [50, 75, 100, 150, 200, 300];
export const OPACITY_STEPS = [30, 50, 65, 80, 100];
export const PARTNER_STEPS = [6, 12, 25, 50];

export const MODES = [
  { value: "centre", label: "Centre zone", title: "Arcs from the centre zone to its partners (the panel's Spider view)" },
  { value: "pairs", label: "All pairs", title: "The largest zone pairs of the panel's filters (the panel's table)" },
];

export const DRAPES = [
  { value: "lifted", label: "Lifted", title: "Absolute curves a few metres above the sampled terrain" },
  { value: "projected", label: "Projected", title: "The game's decal style: projected onto whatever is below (roads, buildings, terrain)" },
];

/**
 * The queries the C# side runs for the panel's current filters. spider: the panel's spider query without the radar block (cheap); matrix: the panel's matrix query without
 * extra dimensions, intra-zone rows dropped and at most MAX_ARCS pairs. Both are the flat objects of toQuery (the keys of GET /state/od_*).
 */
export function worldQueries(filter) {
  const spider = toQuery(filter, "spider", { radar: "none" });
  const matrix = toQuery(filter, "matrix", { top: MAX_ARCS });
  delete matrix.by;
  matrix.internal = false;
  matrix.top = MAX_ARCS;
  return { spider, matrix };
}

/** A string that changes exactly when the queries change (used to push only real changes). */
export function queriesSignature(q) {
  return JSON.stringify([q.spider, q.matrix]);
}

export function clampPct(v, lo, hi, fallback) {
  return clampInt(v, lo, hi, fallback);
}

/** The nearest preset to a percentage (for highlighting the selected step). */
export function nearestStep(steps, v) {
  let best = steps[0];
  for (const s of steps) if (Math.abs(s - v) < Math.abs(best - v)) best = s;
  return best;
}

export function parseStatus(text) {
  if (typeof text !== "string" || !text) return null;
  try {
    const o = JSON.parse(text);
    return o && typeof o === "object" ? o : null;
  } catch (e) {
    return null;
  }
}

const STATE_TEXT = {
  off: "Off",
  waiting: "Waiting for the panel",
  ok: "Drawing",
  empty: "Nothing to draw",
  error: "Cannot draw",
  demo: "Needs recorded data",
  disabled: "Switched off after errors",
};

/** { tone: "ok"|"warn"|"bad"|"idle", title, detail } for the status line of the tab. */
export function describeStatus(status, enabled) {
  if (!status) return { tone: "idle", title: enabled ? "Waiting for the game" : "Off", detail: "" };
  const state = status.state || "off";
  const tone = state === "ok" ? "ok" : state === "disabled" || state === "error" ? "bad" : state === "off" ? "idle" : "warn";
  let detail = status.message || "";
  if (state === "ok" && typeof status.fetch_ms === "number") detail += " (read " + status.fetch_ms.toFixed(1) + " ms, build " + (status.build_ms || 0).toFixed(1) + " ms)";
  return { tone, title: STATE_TEXT[state] || state, detail };
}

/** A caption for the legend of what is drawn. */
export function legendText(mode, direction) {
  if (mode === "pairs") return "Each arc runs origin to destination; the arrowhead marks the destination. The two directions of a pair bow to opposite sides.";
  const dir = direction === "out" ? "out of" : direction === "in" ? "into" : "out of and into";
  return "Arcs run " + dir + " the centre zone; the arrowhead marks the destination. The two directions of a pair bow to opposite sides.";
}
