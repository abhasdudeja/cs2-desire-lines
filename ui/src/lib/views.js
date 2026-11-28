// Derived data of the views (selectors) and the export text of each view. Pure: both take the store state.
import { buildTable, sortRows, buildCompare, sortCompare, modeTotals } from "./aggregate.js";
import { mergePartners } from "./spiderLayout.js";
import { buildGrid, gridExportRows } from "./gridModel.js";
import { radarAxes } from "./radar.js";
import { toCsv, toJsonExport, exportStem } from "./csv.js";
import { describe, daySpec, toQuery } from "./filters.js";
import { MODES, sliceRangeLabel } from "./format.js";

let tableCache = { body: null, key: "", out: null };

/** The table view: rows grouped and sorted, the mode totals, whether the server cut the list. */
export function selectTable(state) {
  const body = state.matrix.body;
  const f = state.filter;
  const s = state.sort.table;
  const key = f.groupBy.join(",") + "|" + s.col + "|" + s.dir;
  if (tableCache.body === body && tableCache.key === key && tableCache.out) return tableCache.out;
  if (!body) return { rows: [], total: 0, count: 0, truncated: false, rowsTotal: 0, modes: {} };
  const t = buildTable(body, f.groupBy);
  sortRows(t.rows, s.col, s.dir);
  const out = { ...t, modes: modeTotals(t.rows) };
  tableCache = { body, key, out };
  return out;
}

let compareCache = { body: null, key: "", out: null };

export function selectCompare(state) {
  const body = state.compare.body;
  const s = state.sort.compare;
  const key = s.col + "|" + s.dir;
  if (compareCache.body === body && compareCache.key === key && compareCache.out) return compareCache.out;
  if (!body) return null;
  const c = buildCompare(body, 8);
  sortCompare(c.rows, s.col, s.dir);
  compareCache = { body, key, out: c };
  return c;
}

let gridCache = { body: null, key: "", out: null };

/** The zone grid model: built from the matrix body the grid read returned (opts: sort, partners); cached while the body and the options stay the same. */
export function selectGrid(state, opts = {}) {
  const body = state.matrix.body;
  const key = state.filter.direction + "|" + (opts.sort || "busiest") + "|" + (opts.partners ?? 5);
  if (gridCache.body === body && gridCache.key === key && gridCache.out) return gridCache.out;
  const out = buildGrid(body, { direction: state.filter.direction, sort: opts.sort, partners: opts.partners });
  gridCache = { body, key, out };
  return out;
}

export function selectSpider(state) {
  const body = state.spider.body;
  if (!body) return null;
  return { body, partners: mergePartners(body, state.filter.direction), axes: body.found === false ? [] : radarAxes(body, body.zone) };
}

function sliceText(f) {
  return sliceRangeLabel(f.sliceFrom, f.sliceTo);
}

function stem(view, state, dayText) {
  return exportStem(view, dayText, sliceText(state.filter));
}

const dimTitle = { purpose: "purpose", o_type: "origin_type", d_type: "destination_type", line: "line", slice: "slice" };

/** { stem, csv, json, rows } for the view, or null when there is nothing to export. */
export function buildExport(view, state) {
  const f = state.filter;
  const meta = describe(f);
  if (view === "table") {
    const t = selectTable(state);
    if (!t.rows.length) return null;
    const present = MODES.filter((m) => t.rows.some((r) => r.modes[m] > 0));
    const cols = [
      { key: "origin", title: "origin" },
      { key: "destination", title: "destination" },
      ...f.groupBy.map((g) => ({ get: (r) => r.dims[g], title: dimTitle[g] || g })),
      { key: "value", title: f.measure },
      { get: (r) => Math.round(r.share * 10000) / 100, title: "share_pct" },
      { get: (r) => Math.round(r.shareOfOrigin * 10000) / 100, title: "share_of_origin_pct" },
      { key: "dominant", title: "dominant_mode" },
      ...present.map((m) => ({ get: (r) => Math.round((r.modes[m] || 0) * 10) / 10, title: "mode_" + m })),
    ];
    return {
      stem: stem("table", state, daySpec(f.day)),
      csv: toCsv(cols, t.rows),
      json: toJsonExport("table", meta, state.source, state.queries.matrix, state.matrix.body),
      rows: t.rows.length,
    };
  }
  if (view === "spider" || view === "radar") {
    const sp = selectSpider(state);
    if (!sp) return null;
    if (view === "spider") {
      const rows = sp.partners;
      if (!rows.length) return null;
      const present = MODES.filter((m) => rows.some((r) => r.modes[m] > 0));
      const cols = [
        { get: () => sp.body.zone, title: "centre" },
        { key: "zone", title: "partner" },
        { key: "kind", title: "kind" },
        { key: "x", title: "x_m" },
        { key: "z", title: "z_m" },
        { key: "value", title: f.measure },
        { key: "out", title: "out" },
        { key: "in", title: "in" },
        { get: (r) => Math.round(r.share * 10000) / 100, title: "share_pct" },
        { key: "dominant", title: "dominant_mode" },
        { key: "distance_m", title: "distance_m" },
        { key: "bearing_deg", title: "bearing_deg" },
        ...present.map((m) => ({ get: (r) => r.modes[m] || 0, title: "mode_" + m })),
      ];
      return { stem: stem("spider", state, daySpec(f.day)) + "_" + sp.body.zone, csv: toCsv(cols, rows), json: toJsonExport("spider", meta, state.source, state.queries.spider, sp.body), rows: rows.length };
    }
    const rows = [];
    for (const a of sp.axes) a.labels.forEach((l, i) => rows.push({ zone: sp.body.zone, axis: a.key, label: l, out_share: a.out[i] ?? 0, in_share: a.in[i] ?? 0, out_n: a.outN[i] ?? "", in_n: a.inN[i] ?? "" }));
    if (!rows.length) return null;
    const cols = ["zone", "axis", "label", "out_share", "in_share", "out_n", "in_n"].map((k) => ({ key: k, title: k }));
    return { stem: stem("radar", state, daySpec(f.day)) + "_" + sp.body.zone, csv: toCsv(cols, rows), json: toJsonExport("radar", meta, state.source, state.queries.spider, sp.body), rows: rows.length };
  }
  if (view === "grid") {
    if (!state.matrix.body || state.matrix.purpose !== "grid") return null;
    const rows = gridExportRows(state.matrix.body, f.direction);
    if (!rows.length) return null;
    const present = MODES.filter((m) => rows.some((r) => r.modes[m] > 0));
    const cols = [
      { key: "zone", title: "zone" },
      { key: "partner", title: "partner" },
      { key: "value", title: f.measure },
      { key: "out", title: "out" },
      { key: "in", title: "in" },
      { key: "dominant", title: "dominant_mode" },
      ...present.map((m) => ({ get: (r) => Math.round((r.modes[m] || 0) * 10) / 10, title: "mode_" + m })),
    ];
    return { stem: stem("grid", state, daySpec(f.day)), csv: toCsv(cols, rows), json: toJsonExport("grid", meta, state.source, state.queries.matrix, state.matrix.body), rows: rows.length };
  }
  if (view === "compare") {
    const c = selectCompare(state);
    if (!c || !c.rows.length) return null;
    const cols = ["origin", "destination", "a", "b", "delta", "delta_pct", "share_a", "share_b", "share_delta_pp"].map((k) => ({ key: k, title: k }));
    return {
      stem: "od_compare_" + String(daySpec(f.cmpA)).replace(/[^0-9a-z-]/gi, "_") + "_vs_" + String(daySpec(f.cmpB)).replace(/[^0-9a-z-]/gi, "_"),
      csv: toCsv(cols, c.rows),
      json: toJsonExport("compare", meta, state.source, state.queries.compare, state.compare.body),
      rows: c.rows.length,
    };
  }
  if (view === "recorder") {
    const d = state.days.body;
    if (!d || !Array.isArray(d.days) || !d.days.length) return null;
    const cols = ["day", "trips", "est", "cycles", "cells", "zones", "closed", "bytes"].map((k) => ({ key: k, title: k }));
    return { stem: "od_days", csv: toCsv(cols, d.days), json: toJsonExport("days", [], state.source, null, d), rows: d.days.length };
  }
  return null;
}

export { toQuery };
