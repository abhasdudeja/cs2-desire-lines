// The panel's filter model and its translation to the query of the OD reads (flat object, the keys of GET /state/od_*). Pure.
import { clampInt, clampSlice, sliceRangeLabel, typeLabel, modeLabel, purposeLabel } from "./format.js";
import { t } from "./i18n.js";

export const DIRECTIONS = ["out", "in", "both"];
export const MEASURES = ["trips", "est", "pax"];
export const GROUP_DIMS = ["purpose", "o_type", "d_type", "line", "slice"];
// WORLD begin: "world" is the in-world overlays tab (ui/WorldView.js)
export const VIEWS = ["table", "spider", "grid", "radar", "compare", "recorder", "world"];
// WORLD end

export const DEFAULT_FILTER = Object.freeze({
  day: { from: "latest", to: null }, // "latest" | "all" | day number; to = day number or null
  cmpA: { from: null, to: null }, // compare: day A (null = filled in from the recorded days)
  cmpB: { from: "latest", to: null },
  sliceFrom: 0,
  sliceTo: 11,
  origins: [],
  dests: [],
  anyZones: [], // either end: trips that start OR end in one of these zones
  classes: [],
  purposes: [],
  oTypes: [],
  dTypes: [],
  line: "",
  minTrips: 0,
  topN: 12, // spider partners
  tableTop: 600, // matrix rows requested
  direction: "both",
  measure: "trips",
  internal: true,
  centre: "",
  groupBy: [], // extra table dimensions besides origin / destination (class is always requested for the mode split)
  view: "table",
  radarAxis: "typology",
});

function cloneDay(d) {
  return { from: d && d.from !== undefined ? d.from : null, to: d && d.to !== undefined ? d.to : null };
}

export function cloneFilter(f) {
  return {
    ...f,
    day: cloneDay(f.day),
    cmpA: cloneDay(f.cmpA),
    cmpB: cloneDay(f.cmpB),
    origins: [...f.origins],
    dests: [...f.dests],
    anyZones: [...f.anyZones],
    classes: [...f.classes],
    purposes: [...f.purposes],
    oTypes: [...f.oTypes],
    dTypes: [...f.dTypes],
    groupBy: [...f.groupBy],
  };
}

export function newFilter() {
  return cloneFilter(DEFAULT_FILTER);
}

function strList(v) {
  return Array.isArray(v) ? v.filter((x) => typeof x === "string" && x.length > 0 && x.length < 120).slice(0, 200) : [];
}

function dayVal(v) {
  if (v === "latest" || v === "all") return v;
  const n = Number(v);
  return Number.isInteger(n) && n >= 0 && n < 100000 ? n : null;
}

function sanitizeDay(d, fallback) {
  if (!d || typeof d !== "object") return cloneDay(fallback);
  const from = dayVal(d.from);
  const to = dayVal(d.to);
  return { from: from === null ? fallback.from : from, to: typeof to === "number" ? to : null };
}

/** Merges a stored / foreign object onto the defaults, dropping anything of the wrong type: a restored state can never break the panel. */
export function sanitizeFilter(raw) {
  const f = newFilter();
  if (!raw || typeof raw !== "object") return f;
  f.day = sanitizeDay(raw.day, DEFAULT_FILTER.day);
  f.cmpA = sanitizeDay(raw.cmpA, DEFAULT_FILTER.cmpA);
  f.cmpB = sanitizeDay(raw.cmpB, DEFAULT_FILTER.cmpB);
  f.sliceFrom = clampSlice(raw.sliceFrom, 0);
  f.sliceTo = clampSlice(raw.sliceTo, 11);
  if (f.sliceFrom > f.sliceTo) [f.sliceFrom, f.sliceTo] = [f.sliceTo, f.sliceFrom];
  f.origins = strList(raw.origins);
  f.dests = strList(raw.dests);
  f.anyZones = strList(raw.anyZones);
  f.classes = strList(raw.classes);
  f.purposes = strList(raw.purposes);
  f.oTypes = strList(raw.oTypes);
  f.dTypes = strList(raw.dTypes);
  f.groupBy = strList(raw.groupBy).filter((g) => GROUP_DIMS.includes(g));
  f.line = typeof raw.line === "string" ? raw.line.slice(0, 60) : "";
  f.minTrips = clampInt(raw.minTrips, 0, 1000000, 0);
  f.topN = clampInt(raw.topN, 1, 100, 12);
  f.tableTop = clampInt(raw.tableTop, 10, 5000, 600);
  f.direction = DIRECTIONS.includes(raw.direction) ? raw.direction : "both";
  f.measure = MEASURES.includes(raw.measure) ? raw.measure : "trips";
  f.internal = raw.internal !== false;
  f.centre = typeof raw.centre === "string" ? raw.centre.slice(0, 120) : "";
  f.view = VIEWS.includes(raw.view) ? raw.view : "table";
  f.radarAxis = ["modes", "purposes", "time_of_day", "compass", "typology", "partners"].includes(raw.radarAxis) ? raw.radarAxis : "typology";
  return f;
}

/** { from, to } to the day text of the reads: "latest" | "all" | "N" | "N-M". */
export function daySpec(d) {
  if (!d || d.from === null || d.from === undefined) return "latest";
  if (d.from === "latest" || d.from === "all") return d.from;
  if (typeof d.to === "number" && d.to !== d.from) {
    const lo = Math.min(d.from, d.to);
    const hi = Math.max(d.from, d.to);
    return lo + "-" + hi;
  }
  return String(d.from);
}

export function daySpecLabel(d) {
  const s = daySpec(d);
  if (s === "latest") return t("Day.LatestLower");
  if (s === "all") return t("Day.AllLower");
  return s.includes("-") ? t("Day.RangeLower", { RANGE: s }) : t("Day.OneLower", { DAY: s });
}

export function isFullDay(f) {
  return f.sliceFrom === 0 && f.sliceTo === 11;
}

function shared(f) {
  const q = {};
  if (!isFullDay(f)) q.slice = f.sliceFrom === f.sliceTo ? String(f.sliceFrom) : f.sliceFrom + "-" + f.sliceTo;
  if (f.classes.length) q.class = f.classes;
  if (f.purposes.length) q.purpose = f.purposes;
  if (f.oTypes.length) q.o_type = f.oTypes;
  if (f.dTypes.length) q.d_type = f.dTypes;
  if (f.line.trim()) q.line = f.line.trim();
  if (f.origins.length) q.origin = f.origins;
  if (f.dests.length) q.dest = f.dests;
  if (f.anyZones.length) q.any_zone = f.anyZones;
  if (f.measure !== "trips") q.measure = f.measure;
  if (f.minTrips > 0) q.min = f.minTrips;
  return q;
}

/** The dimensions requested from the matrix: class always (the mode split), then the user's extra grouping. */
export function matrixDims(f) {
  const dims = ["class"];
  for (const g of f.groupBy) if (!dims.includes(g)) dims.push(g);
  return dims;
}

/** kind: "matrix" | "spider" | "compare". Returns the flat object the C# side turns into the HTTP query. */
export function toQuery(f, kind, opts = {}) {
  const q = shared(f);
  if (kind === "matrix") {
    q.day = daySpec(f.day);
    q.by = matrixDims(f);
    q.top = clampInt(opts.top ?? f.tableTop, 1, 5000, 600);
    if (!f.internal) q.internal = false;
    return q;
  }
  if (kind === "spider") {
    q.day = daySpec(f.day);
    q.zone = f.centre;
    q.direction = f.direction;
    q.top_n = clampInt(f.topN, 1, 100, 12);
    q.radar = opts.radar || "centre";
    return q;
  }
  if (kind === "compare") {
    q.day_a = daySpec(f.cmpA);
    q.day_b = daySpec(f.cmpB);
    q.top = clampInt(opts.top ?? 400, 1, 1000, 400);
    q.sort = opts.sort || "delta";
    q.per_day = true;
    return q;
  }
  throw new Error("unknown query kind " + kind);
}

/** Swaps origin and destination zones and typologies ("outside -> res_low" becomes "res_low -> outside"). */
export function swapOD(f) {
  const g = cloneFilter(f);
  [g.origins, g.dests] = [g.dests, g.origins];
  [g.oTypes, g.dTypes] = [g.dTypes, g.oTypes];
  return g;
}

function list(a, fmt = (x) => x) {
  return a.length <= 3 ? a.map(fmt).join(", ") : a.slice(0, 3).map(fmt).join(", ") + " +" + (a.length - 3);
}

/** Human summary of the active filters, as short strings ("from Downtown", "time 06-10"), in the active language (the JSON export's `filter` field uses it too). */
export function describe(f) {
  const out = [daySpecLabel(f.day)];
  if (!isFullDay(f)) out.push(t("Describe.Time", { RANGE: sliceRangeLabel(f.sliceFrom, f.sliceTo) }));
  if (f.origins.length) out.push(t("Describe.From", { LIST: list(f.origins) }));
  if (f.dests.length) out.push(t("Describe.To", { LIST: list(f.dests) }));
  if (f.anyZones.length) out.push(t("Describe.AnyZone", { LIST: list(f.anyZones) }));
  if (f.oTypes.length) out.push(t("Describe.OriginType", { LIST: list(f.oTypes, typeLabel) }));
  if (f.dTypes.length) out.push(t("Describe.DestType", { LIST: list(f.dTypes, typeLabel) }));
  if (f.classes.length) out.push(t("Describe.Mode", { LIST: list(f.classes, modeLabel) }));
  if (f.purposes.length) out.push(t("Describe.Purpose", { LIST: list(f.purposes, purposeLabel) }));
  if (f.line.trim()) out.push(t("Describe.Line", { LINE: f.line.trim() }));
  if (f.minTrips > 0) out.push(t("Describe.Min", { N: String(f.minTrips) }));
  if (!f.internal) out.push(t("Describe.NoIntra"));
  if (f.measure !== "trips") out.push(t("Describe.Measure", { VALUE: t("Unit.Lower." + f.measure) }));
  return out;
}

export function isDefaultFilters(f) {
  const d = DEFAULT_FILTER;
  return (
    daySpec(f.day) === daySpec(d.day) && isFullDay(f) && !f.origins.length && !f.dests.length && !f.anyZones.length && !f.classes.length && !f.purposes.length &&
    !f.oTypes.length && !f.dTypes.length && !f.line.trim() && f.minTrips === 0 && f.internal && f.measure === "trips"
  );
}

/**
 * Fills compare days that are still unset from the recorded days: the two latest CLOSED days when there are two (a day in progress is partial and would show
 * as a loss), else the day before the latest and the latest. days: [{ day, closed }] or plain day numbers.
 */
export function fillCompareDays(f, days) {
  const g = cloneFilter(f);
  if (g.cmpA.from !== null && g.cmpA.from !== undefined) return g;
  const list = days.map((d) => (typeof d === "number" ? { day: d, closed: true } : d)).sort((a, b) => a.day - b.day);
  const closed = list.filter((d) => d.closed !== false);
  if (closed.length >= 2) {
    g.cmpA = { from: closed[closed.length - 2].day, to: null };
    g.cmpB = { from: closed[closed.length - 1].day, to: null };
  } else if (list.length >= 2) {
    g.cmpA = { from: list[list.length - 2].day, to: null };
  } else {
    g.cmpA = { from: list.length ? list[0].day : "latest", to: null };
  }
  return g;
}

/** Sets the centre zone to the first zone of the list when it is empty or unknown. */
export function ensureCentre(f, zoneNames) {
  if (f.centre && zoneNames.includes(f.centre)) return f;
  if (!zoneNames.length) return f;
  const g = cloneFilter(f);
  g.centre = zoneNames[0];
  return g;
}

/**
 * The zone before (step -1) or after (step 1) the current one, by name and wrapping around: districts only, or every zone when the city has no districts.
 * From a zone outside the list (a grid cell, outside) it enters the list at its start or end. null when there is no other zone to go to.
 */
export function stepZone(zones, current, step) {
  const districts = zones.filter((z) => z.kind === "district");
  const names = (districts.length ? districts : zones).map((z) => z.zone).sort((a, b) => a.localeCompare(b));
  if (!names.length) return null;
  const i = names.indexOf(current);
  const next = i < 0 ? (step > 0 ? names[0] : names[names.length - 1]) : names[(i + step + names.length) % names.length];
  return next === current ? null : next;
}

/** Toggles a value in a list field, returning a new list. */
export function toggled(list_, value) {
  return list_.includes(value) ? list_.filter((x) => x !== value) : [...list_, value];
}
