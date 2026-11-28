// Formatting helpers and the fixed vocabularies of the OD panel. Pure: no DOM, no React, no game.

export const MODES = ["pedestrian", "car", "bus", "taxi", "truck", "tram", "train", "subway", "ferry", "ship", "aircraft", "bicycle", "service", "other"];
export const DEFAULT_MODES = ["pedestrian", "car", "bus", "taxi", "truck"];

// one colour per mode, validated for legibility on the dark panel; the same colours colour spider lines, mode bars and legends
export const MODE_COLORS = {
  pedestrian: "#7ed36b",
  car: "#5aa9ff",
  bus: "#ffb347",
  taxi: "#f2e15b",
  truck: "#c28bff",
  tram: "#ff7aa8",
  train: "#ff6b5e",
  subway: "#46d1c4",
  ferry: "#6fd3ff",
  ship: "#8aa1ff",
  aircraft: "#d8d8d8",
  bicycle: "#b6e36a",
  service: "#c7a37a",
  other: "#9aa4b2",
};

export const PURPOSE_GROUPS = ["work", "school", "shopping", "home", "leisure", "service", "other"];

// typology filter values (the mod's names); "res" stands for every res_*
export const TYPOLOGIES = [
  "res", "res_low", "res_medium", "res_high", "res_row", "res_mixed",
  "commercial", "industrial", "office", "service", "transit_stop", "transit_station", "outside", "other",
];

export const TYPE_LABELS = {
  res: "Residential (any)",
  res_low: "Res low",
  res_medium: "Res medium",
  res_high: "Res high",
  res_row: "Res row",
  res_mixed: "Res mixed",
  res_other: "Res other",
  commercial: "Commercial",
  industrial: "Industrial",
  office: "Office",
  service: "Service",
  transit_stop: "Transit stop",
  transit_station: "Transit station",
  transit: "Transit",
  outside: "Outside",
  other: "Other",
  "?": "Unknown",
};

export const SLICE_LABELS = ["00-02", "02-04", "04-06", "06-08", "08-10", "10-12", "12-14", "14-16", "16-18", "18-20", "20-22", "22-24"];

export function cap(s) {
  const t = String(s ?? "");
  return t.length ? t[0].toUpperCase() + t.slice(1).replace(/_/g, " ") : t;
}

export function typeLabel(t) {
  return TYPE_LABELS[t] || cap(t);
}

export function modeColor(m) {
  return MODE_COLORS[m] || MODE_COLORS.other;
}

export function fmtInt(n) {
  const v = Number(n);
  if (!Number.isFinite(v)) return "-";
  return Math.round(v).toString().replace(/\B(?=(\d{3})+(?!\d))/g, ",");
}

export function fmtNum(n, decimals = 1) {
  const v = Number(n);
  if (!Number.isFinite(v)) return "-";
  if (Math.abs(v) >= 1000) return fmtInt(v);
  const s = v.toFixed(decimals);
  return s.replace(/\.0+$/, "").replace(/(\.\d*?)0+$/, "$1");
}

/** 0.1234 -> "12.3%" ; share is a fraction. */
export function fmtPct(share, decimals = 1) {
  const v = Number(share);
  if (!Number.isFinite(v)) return "-";
  return (v * 100).toFixed(decimals) + "%";
}

/** A signed value: +12 / -3 / 0 */
export function fmtDelta(n) {
  const v = Number(n);
  if (!Number.isFinite(v)) return "-";
  const r = Math.round(v);
  return (r > 0 ? "+" : "") + fmtInt(r);
}

/** A signed percentage that is already in percent units (the mod's delta_pct): +12.3% */
export function fmtDeltaPct(p) {
  const v = Number(p);
  if (!Number.isFinite(v)) return "-";
  return (v > 0 ? "+" : "") + v.toFixed(1) + "%";
}

export function fmtMs(ms) {
  const v = Number(ms);
  if (!Number.isFinite(v)) return "-";
  return v < 10 ? v.toFixed(1) + " ms" : Math.round(v) + " ms";
}

export function fmtBytes(n) {
  const v = Number(n);
  if (!Number.isFinite(v)) return "-";
  if (v < 1024) return v + " B";
  if (v < 1024 * 1024) return (v / 1024).toFixed(1) + " KB";
  return (v / 1024 / 1024).toFixed(1) + " MB";
}

/** "06-08" .. "10-12" style label of a slice range. */
export function sliceRangeLabel(from, to) {
  const f = clampSlice(from, 0);
  const t = clampSlice(to, 11);
  if (f === 0 && t === 11) return "all day";
  return SLICE_LABELS[f].slice(0, 2) + "-" + SLICE_LABELS[Math.max(f, t)].slice(3);
}

export function clampSlice(v, fallback) {
  const n = Math.round(Number(v));
  if (!Number.isFinite(n)) return fallback;
  return Math.max(0, Math.min(11, n));
}

export function clampInt(v, lo, hi, fallback) {
  const n = Math.round(Number(v));
  if (!Number.isFinite(n)) return fallback;
  return Math.max(lo, Math.min(hi, n));
}

/** Shortens a long zone name for a chart label. */
export function shortName(name, max = 16) {
  const s = String(name ?? "");
  return s.length <= max ? s : s.slice(0, max - 1) + "…";
}

/** Escapes text for the few places that build markup strings (none today; kept for exports that embed names in HTML). */
export function escapeHtml(s) {
  return String(s ?? "").replace(/[&<>"']/g, (c) => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" })[c]);
}
