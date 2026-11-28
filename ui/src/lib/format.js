// Formatting helpers and the fixed vocabularies of the OD panel. Pure: no DOM, no React, no game. Every visible text and every number separator comes from lib/i18n.js
// (the catalogues in ui/locales), so the helpers below follow the language the game (or the preview's ?locale=) selected.
import { t, formatInt, localizeDecimal } from "./i18n.js";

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

// ids that have a "Type.<id>" text in the catalogues ("?" is the unknown type: "Type.unknown")
export const TYPE_IDS = [
  "res", "res_low", "res_medium", "res_high", "res_row", "res_mixed", "res_other", "commercial", "industrial", "office", "service",
  "transit_stop", "transit_station", "transit", "outside", "other",
];

export const SLICE_LABELS = ["00-02", "02-04", "04-06", "06-08", "08-10", "10-12", "12-14", "14-16", "16-18", "18-20", "20-22", "22-24"];

export function cap(s) {
  const txt = String(s ?? "");
  return txt.length ? txt[0].toUpperCase() + txt.slice(1).replace(/_/g, " ") : txt;
}

export function typeLabel(id) {
  if (id === "?") return t("Type.unknown");
  return TYPE_IDS.includes(id) ? t("Type." + id) : cap(id);
}

/** "Pedestrian" / "Fußgänger": the text of a mode id; an id without a text (a new mode in the data) is capitalised. */
export function modeLabel(m) {
  return MODES.includes(m) ? t("Mode." + m) : cap(m);
}

export function purposeLabel(p) {
  return PURPOSE_GROUPS.includes(p) ? t("Purpose." + p) : cap(p);
}

export function modeColor(m) {
  return MODE_COLORS[m] || MODE_COLORS.other;
}

export function fmtInt(n) {
  return formatInt(n);
}

export function fmtNum(n, decimals = 1) {
  const v = Number(n);
  if (!Number.isFinite(v)) return "-";
  if (Math.abs(v) >= 1000) return fmtInt(v);
  const s = v.toFixed(decimals);
  return localizeDecimal(s.replace(/\.0+$/, "").replace(/(\.\d*?)0+$/, "$1"));
}

/** 0.1234 -> "12.3%" ; share is a fraction. */
export function fmtPct(share, decimals = 1) {
  const v = Number(share);
  if (!Number.isFinite(v)) return "-";
  return t("Format.Pct", { VALUE: localizeDecimal((v * 100).toFixed(decimals)) });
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
  return t("Format.Pct", { VALUE: (v > 0 ? "+" : "") + localizeDecimal(v.toFixed(1)) });
}

export function fmtMs(ms) {
  const v = Number(ms);
  if (!Number.isFinite(v)) return "-";
  return t("Format.Ms", { VALUE: v < 10 ? localizeDecimal(v.toFixed(1)) : String(Math.round(v)) });
}

export function fmtBytes(n) {
  const v = Number(n);
  if (!Number.isFinite(v)) return "-";
  if (v < 1024) return t("Format.Bytes", { VALUE: String(v) });
  if (v < 1024 * 1024) return t("Format.KiloBytes", { VALUE: localizeDecimal((v / 1024).toFixed(1)) });
  return t("Format.MegaBytes", { VALUE: localizeDecimal((v / 1024 / 1024).toFixed(1)) });
}

/** "06-08" .. "10-12" style label of a slice range. */
export function sliceRangeLabel(from, to) {
  const f = clampSlice(from, 0);
  const to_ = clampSlice(to, 11);
  if (f === 0 && to_ === 11) return t("Format.AllDay");
  return SLICE_LABELS[f].slice(0, 2) + "-" + SLICE_LABELS[Math.max(f, to_)].slice(3);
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
  return s.length <= max ? s : s.slice(0, Math.max(1, max - 3)) + "...";
}

/** Escapes text for the few places that build markup strings (none today; kept for exports that embed names in HTML). */
export function escapeHtml(s) {
  return String(s ?? "").replace(/[&<>"']/g, (c) => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" })[c]);
}
