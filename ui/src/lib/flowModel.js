// Pure logic of the road-flow section: option lists, the filter the overlay follows (the OD panel's own filter, or the section's copy), and the view model of the status the
// C# side publishes (OdFlowHost.StatusJson, group CS2OdFlow). No React, no host: everything here runs under node --test.
import { toQuery } from "./filters.js";
import { clampInt, clampSlice, modeLabel, purposeLabel, typeLabel, sliceRangeLabel, fmtNum, fmtInt, SLICE_LABELS } from "./format.js";
import { t } from "./i18n.js";

export const WINDOW_OPTIONS = [1, 2, 3, 4, 6, 8, 12];
export const DECAY_OPTIONS = [
  { value: 1, labelKey: "Flow.Decay.None" },
  { value: 0.85, labelKey: "Flow.Decay.Mild" },
  { value: 0.6, labelKey: "Flow.Decay.Strong" },
];
export const WIDTH_OPTIONS = [3, 5, 6, 8, 12, 16];
export const OPACITY_OPTIONS = [0.4, 0.6, 0.85, 1];
export const SCALE_OPTIONS = [10, 25, 50, 100, 250, 500, 1000, 2500];
export const MIN_OPTIONS = [0, 1, 2, 5, 10, 25];
export const CURVE_OPTIONS = [500, 1000, 2000, 3000];

/** Settings the C# side starts with (OdFlowSettings.cs); the status echoes the real ones, these fill the controls before the first status arrives. */
export const FLOW_DEFAULTS = Object.freeze({
  enabled: false,
  window: 6,
  decay: 1,
  max_edges: 20000,
  max_curves: 2000,
  max_path_elements: 800,
  junctions: true,
  riders: false,
  width_m: 6,
  opacity: 0.85,
  y_lift: 0.3,
  projected: false,
  scale_max: 0,
  scale_mode: "sqrt",
  min_value: 0,
  follow: true,
});

// the badge text of a state is the catalogue entry "Flow.State.<state>.Badge"
export const STATES = {
  off: { tone: "mute" },
  no_city: { tone: "warn" },
  recorder_off: { tone: "warn" },
  waiting: { tone: "info" },
  outside_slice: { tone: "info" },
  frozen: { tone: "info" },
  showing: { tone: "ok" },
  faulted: { tone: "err" },
};

// ------------------------------------------------------------------------------------------------------------------------ the filter

/** The keys of the OD reads the overlay uses; everything else of the panel's query (day, by, top, internal, min) means nothing to a live overlay and is dropped. */
const FILTER_KEYS = ["slice", "class", "purpose", "o_type", "d_type", "type", "line", "origin", "dest", "any_zone", "measure"];

function pick(q) {
  const out = {};
  for (const k of FILTER_KEYS) if (q[k] !== undefined && q[k] !== null && !(Array.isArray(q[k]) && q[k].length === 0) && q[k] !== "") out[k] = q[k];
  return out;
}

/** The overlay's query from the OD panel's filter model (src/lib/filters.js). */
export function panelFlowQuery(filter) {
  if (!filter) return {};
  return pick(toQuery(filter, "matrix"));
}

export function defaultOwn() {
  return { sliceFrom: 0, sliceTo: 11, origins: [], dests: [], anyZones: [], classes: [], purposes: [], oTypes: [], dTypes: [], line: "", measure: "trips" };
}

function strList(v) {
  return Array.isArray(v) ? v.filter((x) => typeof x === "string" && x.length > 0 && x.length < 120).slice(0, 200) : [];
}

export function sanitizeOwn(raw) {
  const o = defaultOwn();
  if (!raw || typeof raw !== "object") return o;
  o.sliceFrom = clampSlice(raw.sliceFrom, 0);
  o.sliceTo = clampSlice(raw.sliceTo, 11);
  if (o.sliceFrom > o.sliceTo) [o.sliceFrom, o.sliceTo] = [o.sliceTo, o.sliceFrom];
  o.origins = strList(raw.origins);
  o.dests = strList(raw.dests);
  o.anyZones = strList(raw.anyZones);
  o.classes = strList(raw.classes);
  o.purposes = strList(raw.purposes);
  o.oTypes = strList(raw.oTypes);
  o.dTypes = strList(raw.dTypes);
  o.line = typeof raw.line === "string" ? raw.line.slice(0, 60) : "";
  o.measure = ["trips", "est", "pax"].includes(raw.measure) ? raw.measure : "trips";
  return o;
}

/** The overlay's query from the section's own filter copy. */
export function ownFlowQuery(own) {
  const o = sanitizeOwn(own);
  const q = {};
  if (!(o.sliceFrom === 0 && o.sliceTo === 11)) q.slice = o.sliceFrom === o.sliceTo ? String(o.sliceFrom) : o.sliceFrom + "-" + o.sliceTo;
  if (o.classes.length) q.class = o.classes;
  if (o.purposes.length) q.purpose = o.purposes;
  if (o.oTypes.length) q.o_type = o.oTypes;
  if (o.dTypes.length) q.d_type = o.dTypes;
  if (o.line.trim()) q.line = o.line.trim();
  if (o.origins.length) q.origin = o.origins;
  if (o.dests.length) q.dest = o.dests;
  if (o.anyZones.length) q.any_zone = o.anyZones;
  if (o.measure !== "trips") q.measure = o.measure;
  return q;
}

/** A stable text of a query (keys sorted, arrays as given), to tell whether the filter really changed. */
export function queryKey(q) {
  const keys = Object.keys(q || {}).sort();
  return JSON.stringify(keys.map((k) => [k, q[k]]));
}

/** "from Res high, mode Car": a short human text of a query, for the follow-mode line. */
export function describeQuery(q) {
  const parts = [];
  const list = (v) => (Array.isArray(v) ? v : String(v).split(","));
  if (q.slice !== undefined) {
    const s = String(q.slice).split("-");
    parts.push(t("FlowQuery.Time", { RANGE: sliceRangeLabel(Number(s[0]), Number(s[s.length - 1])) }));
  }
  if (q.class) parts.push(t("FlowQuery.Mode", { LIST: list(q.class).map(modeLabel).join("/") }));
  if (q.purpose) parts.push(t("FlowQuery.Purpose", { LIST: list(q.purpose).map(purposeLabel).join("/") }));
  if (q.o_type) parts.push(t("FlowQuery.From", { LIST: list(q.o_type).map(typeLabel).join("/") }));
  if (q.d_type) parts.push(t("FlowQuery.To", { LIST: list(q.d_type).map(typeLabel).join("/") }));
  if (q.type) parts.push(t("FlowQuery.EitherEnd", { LIST: list(q.type).map(typeLabel).join("/") }));
  if (q.origin) parts.push(t("FlowQuery.Origin", { LIST: list(q.origin).join("/") }));
  if (q.dest) parts.push(t("FlowQuery.Destination", { LIST: list(q.dest).join("/") }));
  if (q.any_zone) parts.push(t("FlowQuery.Zone", { LIST: list(q.any_zone).join("/") }));
  if (q.line) parts.push(t("FlowQuery.Line", { LINE: q.line }));
  if (q.measure && q.measure !== "trips") parts.push(t("FlowQuery.Count", { VALUE: t("Unit.Lower." + q.measure) }));
  return parts.length ? parts.join(", ") : t("FlowQuery.All");
}

// ------------------------------------------------------------------------------------------------------------------------ the status

export function parseStatus(text) {
  if (typeof text !== "string" || text.length === 0) return null;
  try {
    const o = JSON.parse(text);
    return o && typeof o === "object" && o.state ? o : null;
  } catch (e) {
    return null;
  }
}

function num(v, d = 0) {
  return typeof v === "number" && isFinite(v) ? v : d;
}

/** Value text for the legend: whole numbers when large, one decimal when small (decay and expansion make fractions). */
export function fmtFlow(v) {
  v = num(v);
  if (v >= 100 || Number.isInteger(v)) return fmtInt(Math.round(v));
  return fmtNum(v, v >= 10 ? 1 : 2);
}

/** "trips" / "estimated trips" / "passengers": the unit of a flow measure ("trips" | "est" | "pax") in the active language. */
export function flowUnit(measure) {
  return t("Flow.Unit." + (measure === "est" || measure === "pax" ? measure : "trips"));
}

/** Everything the component shows, derived from one status object (null before the first one arrives). */
export function viewStatus(status) {
  if (!status) {
    return { known: false, state: "off", tone: "mute", label: t("Flow.State.unknown.Badge"), message: t("Flow.State.unknown.Message"), enabled: false, recorderOn: false, settings: { ...FLOW_DEFAULTS }, legend: null, window: null, cost: null, canEnableRecorder: false };
  }
  const st = STATES[status.state] || { tone: "mute" };
  const settings = { ...FLOW_DEFAULTS, ...(status.settings || {}) };
  const lg = status.legend;
  let legend = null;
  if (lg && Array.isArray(lg.stops) && lg.stops.length >= 2) {
    const stops = lg.stops.map((s) => ({ t: num(s.t), value: num(s.value), color: String(s.color || "#888888"), width: num(s.width_m), alpha: num(s.alpha, 1) }));
    legend = {
      stops,
      gradientCss: "linear-gradient(to right, " + stops.map((s) => s.color + " " + Math.round(s.t * 100) + "%").join(", ") + ")",
      min: num(lg.min),
      median: num(lg.median),
      max: num(lg.max),
      scaleMax: num(lg.scale_max),
      auto: !!lg.auto_scale,
      mode: lg.scale_mode === "linear" ? "linear" : "sqrt",
      measure: lg.measure || "trips",
      pieces: num(lg.pieces),
      drawn: num(lg.drawn),
      total: num(lg.total),
      empty: num(lg.pieces) === 0,
    };
  }
  const w = status.window || {};
  const cost = status.cost || {};
  return {
    known: true,
    state: status.state,
    tone: st.tone,
    label: STATES[status.state] ? t("Flow.State." + status.state + ".Badge") : String(status.state || "?").toUpperCase(),
    message: stateMessage(status),
    enabled: !!settings.enabled,
    recorderOn: !!status.recorder_enabled,
    canEnableRecorder: status.state === "recorder_off",
    settings,
    filterText: String(status.filter_text || "all trips"),
    filterError: status.filter_error ? String(status.filter_error) : null,
    lastError: status.last_error ? String(status.last_error) : null,
    measure: status.measure || "trips",
    legend,
    window: { size: num(w.size, settings.window), inView: num(w.in_view), trips: num(w.trips_in_view), lastCycleTrips: num(w.last_cycle_trips), lastSlice: num(w.last_cycle_slice, -1), skipped: num(w.cycles_skipped_out_of_slice) },
    cost: {
      hookMsLast: num(cost.hook_ms_last_cycle),
      hookMsWorst: num(cost.hook_ms_worst_cycle),
      offered: num(cost.offered_last_cycle),
      matched: num(cost.matched_last_cycle),
      elements: num(cost.elements_last_cycle),
      truncated: num(cost.truncated_trips_last_cycle),
      buildMs: num(cost.render_build_ms),
      mergeStepMsWorst: num(cost.merge_step_ms_worst),
      overflow: num(cost.pieces_overflow),
      dropped: num(cost.pieces_dropped_weak),
      faults: num(cost.observer_faults) + num(cost.render_faults),
    },
    cyclesText: windowText(w, settings),
  };
}

function windowText(w, settings) {
  const size = num(w.size, settings.window);
  const inView = num(w.in_view);
  return t("Flow.Window.Text", { VIEW: String(inView), SIZE: String(size), COUNT: num(w.trips_in_view) });
}

/**
 * The headline message of a state, in the active language. The C# side sends its own English `message`; the states whose text only depends on fields of the status are
 * rebuilt here from the catalogue (same wording in en-US), the others (faulted: it carries the reason of the fault; unknown states) keep the C# text.
 */
function stateMessage(status) {
  const raw = String(status.message || "");
  const w = status.window || {};
  const slice = SLICE_LABELS[num(status.clock_slice, -1)];
  switch (status.state) {
    case "off":
      return t("Flow.State.off.Message");
    case "no_city":
      return t("Flow.State.no_city.Message");
    case "recorder_off":
      return t("Flow.State.recorder_off.Message");
    case "waiting":
      return status.cycle_in_progress ? t("Flow.State.waiting.Reading") : t("Flow.State.waiting.Message");
    case "outside_slice":
      return slice ? t("Flow.State.outside_slice.Message", { SLICE: slice }) : raw;
    case "frozen":
      return slice ? t("Flow.State.frozen.Message", { SLICE: slice }) : raw;
    case "showing": {
      const size = num(w.size, num((status.settings || {}).window, FLOW_DEFAULTS.window));
      const inView = num(w.in_view);
      return inView < size ? t("Flow.State.showing.Filling", { VIEW: String(inView), SIZE: String(size) }) : t("Flow.State.showing.Message", { COUNT: inView });
    }
    default:
      return raw;
  }
}

/** The sections the user may expect to be filled in "own" mode but are not valid yet; kept tiny: the C# side validates, this only avoids silly requests. */
export function clampSetting(key, value) {
  switch (key) {
    case "window":
      return clampInt(value, 1, 24, 6);
    case "max_curves":
      return clampInt(value, 50, 3000, 2000);
    case "decay": {
      const v = Number(value);
      return isFinite(v) ? Math.min(1, Math.max(0.3, v)) : 1;
    }
    case "width_m": {
      const v = Number(value);
      return isFinite(v) ? Math.min(20, Math.max(1, v)) : 6;
    }
    case "opacity": {
      const v = Number(value);
      return isFinite(v) ? Math.min(1, Math.max(0.1, v)) : 0.85;
    }
    case "scale_max":
    case "min_value": {
      const v = Number(value);
      return isFinite(v) && v >= 0 ? v : 0;
    }
    default:
      return value;
  }
}
