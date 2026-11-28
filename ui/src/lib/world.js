// Pure logic of the World tab (in-world OD arcs): the two queries the C# side runs for the current panel view, and the status texts. No DOM, no React, no game.
import { toQuery } from "./filters.js";
import { clampInt } from "./format.js";
import { t, localizeDecimal } from "./i18n.js";

export const WORLD_GROUP = "CS2OdWorld";
export const MAX_ARCS = 150; // the C# side never draws more (OdWorldLimits.HardCapCurves)

export const WIDTH_STEPS = [50, 75, 100, 150, 200, 300];
export const OPACITY_STEPS = [30, 50, 65, 80, 100];
export const PARTNER_STEPS = [6, 12, 25, 50];

// option lists: labelKey / titleKey are catalogue keys (the component translates them at render time)
export const MODES = [
  { value: "centre", labelKey: "World.Mode.Centre", titleKey: "World.Mode.CentreTip" },
  { value: "pairs", labelKey: "World.Mode.Pairs", titleKey: "World.Mode.PairsTip" },
];

export const DRAPES = [
  { value: "lifted", labelKey: "World.Drape.Lifted", titleKey: "World.Drape.LiftedTip" },
  { value: "projected", labelKey: "World.Drape.Projected", titleKey: "World.Drape.ProjectedTip" },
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

const STATE_IDS = ["off", "waiting", "ok", "empty", "error", "demo", "disabled"]; // "World.State.<id>" in the catalogues

const ms1 = (v) => t("Format.Ms", { VALUE: localizeDecimal(v.toFixed(1)) });

/** { tone: "ok"|"warn"|"bad"|"idle", title, detail } for the status line of the tab. */
export function describeStatus(status, enabled) {
  if (!status) return { tone: "idle", title: enabled ? t("World.State.unknown") : t("World.State.off"), detail: "" };
  const state = status.state || "off";
  const tone = state === "ok" ? "ok" : state === "disabled" || state === "error" ? "bad" : state === "off" ? "idle" : "warn";
  let detail = status.message || "";
  if (state === "ok" && typeof status.fetch_ms === "number") detail += t("World.ReadBuild", { READ: ms1(status.fetch_ms), BUILD: ms1(status.build_ms || 0) });
  return { tone, title: STATE_IDS.includes(state) ? t("World.State." + state) : state, detail };
}

/** A caption for the legend of what is drawn. */
export function legendText(mode, direction) {
  if (mode === "pairs") return t("World.Legend.Pairs");
  return t("World.Legend.Centre." + (direction === "out" || direction === "in" ? direction : "both"));
}
