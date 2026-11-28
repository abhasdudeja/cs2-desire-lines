// Aggregation of od_matrix / od_compare bodies into the rows the table views show. Pure.
import { GROUP_DIMS } from "./filters.js";

const num = (v) => (Number.isFinite(Number(v)) ? Number(v) : 0);

/** The matrix rows have one row per (origin, destination, class, ...by dims); the table groups them by origin, destination and the user's extra dims. */
export function buildTable(body, groupBy = []) {
  const dims = groupBy.filter((g) => GROUP_DIMS.includes(g));
  const rows = body && Array.isArray(body.rows) ? body.rows : [];
  const map = new Map();
  let total = 0;
  const originTotals = new Map();
  for (const r of rows) {
    const value = num(r.value !== undefined ? r.value : r.trips);
    const dimVals = {};
    let key = r.origin + "\u0001" + r.destination;
    for (const d of dims) {
      dimVals[d] = r[d] === undefined || r[d] === null ? "" : String(r[d]);
      key += "\u0001" + dimVals[d];
    }
    let g = map.get(key);
    if (!g) {
      g = { key, origin: r.origin, destination: r.destination, dims: dimVals, value: 0, trips: 0, est: 0, pax: 0, modes: {} };
      map.set(key, g);
    }
    g.value += value;
    g.trips += num(r.trips);
    g.est += num(r.est);
    g.pax += num(r.pax);
    const cls = r.class === undefined ? "all" : String(r.class);
    g.modes[cls] = (g.modes[cls] || 0) + value;
    total += value;
    originTotals.set(r.origin, (originTotals.get(r.origin) || 0) + value);
  }
  const out = [];
  for (const g of map.values()) {
    g.share = total > 0 ? g.value / total : 0;
    const ot = originTotals.get(g.origin) || 0;
    g.shareOfOrigin = ot > 0 ? g.value / ot : 0;
    let best = "";
    let bestV = -1;
    for (const [m, v] of Object.entries(g.modes)) {
      if (v > bestV) {
        bestV = v;
        best = m;
      }
    }
    g.dominant = best;
    out.push(g);
  }
  return { rows: out, total, count: out.length, truncated: !!(body && body.truncated), rowsTotal: num(body && body.totals && body.totals.rows_total) };
}

const dimOrder = (c) => (c === "slice" ? "num" : "str");

/** Sorts table rows in place by a column: origin, destination, value, share, dominant or any group dimension. Ties break on origin, destination. */
export function sortRows(rows, col, dir = "desc") {
  const sgn = dir === "asc" ? 1 : -1;
  const get = (r) => {
    if (col === "origin" || col === "destination" || col === "dominant") return r[col];
    if (col === "value" || col === "share" || col === "shareOfOrigin" || col === "trips") return r[col];
    return r.dims && r.dims[col] !== undefined ? (dimOrder(col) === "num" ? Number(r.dims[col]) : r.dims[col]) : 0;
  };
  rows.sort((a, b) => {
    const x = get(a);
    const y = get(b);
    let c = 0;
    if (typeof x === "number" && typeof y === "number") c = x - y;
    else c = String(x).localeCompare(String(y));
    if (c !== 0) return c * sgn;
    const t = String(a.origin).localeCompare(String(b.origin)) || String(a.destination).localeCompare(String(b.destination));
    return t;
  });
  return rows;
}

/** Sum of the mode shares over a list of table rows: { mode: value } sorted by value. */
export function modeTotals(rows) {
  const m = {};
  for (const r of rows) for (const [k, v] of Object.entries(r.modes)) m[k] = (m[k] || 0) + v;
  return m;
}

/** Entries of a mode map as [mode, value, share] sorted by value descending. */
export function modeEntries(modes) {
  const entries = Object.entries(modes || {}).filter(([, v]) => v > 0);
  const total = entries.reduce((s, [, v]) => s + v, 0);
  entries.sort((a, b) => b[1] - a[1]);
  return entries.map(([m, v]) => [m, v, total > 0 ? v / total : 0]);
}

/** Zones of a matrix / spider body as [{zone, kind, x, z, out, in, internal}] sorted by name. */
export function zoneCatalog(body) {
  const zs = body && Array.isArray(body.zones) ? body.zones : [];
  return zs
    .filter((z) => z && typeof z.zone === "string" && z.zone !== "?")
    .map((z) => ({ zone: z.zone, kind: z.kind || "district", x: z.x, z: z.z, out: num(z.out), in: num(z.in), internal: num(z.internal) }))
    .sort((a, b) => a.zone.localeCompare(b.zone));
}

/** Distinct line names seen in matrix rows (needs the "line" dimension). */
export function lineNames(body) {
  const set = new Set();
  const rows = body && Array.isArray(body.rows) ? body.rows : [];
  for (const r of rows) if (r.line) for (const p of String(r.line).split("+")) set.add(p.trim());
  return [...set].sort();
}

// ------------------------------------------------------------------------------------------------ compare

/** od_compare body to the lists the compare view shows. Rows keep the server's order; gains / losses are the biggest movers. */
export function buildCompare(body, topEach = 8) {
  const rows = body && Array.isArray(body.rows) ? body.rows.map((r) => ({ ...r, key: r.origin + "\u0001" + r.destination })) : [];
  const gains = rows.filter((r) => r.delta > 0).sort((a, b) => b.delta - a.delta).slice(0, topEach);
  const losses = rows.filter((r) => r.delta < 0).sort((a, b) => a.delta - b.delta).slice(0, topEach);
  let maxAbs = 0;
  for (const r of gains.concat(losses)) maxAbs = Math.max(maxAbs, Math.abs(r.delta));
  const totalA = num(body && body.a && body.a.total);
  const totalB = num(body && body.b && body.b.total);
  return {
    rows,
    gains,
    losses,
    maxAbs,
    totalA,
    totalB,
    totalDelta: num(body && body.total_delta),
    totalDeltaPct: num(body && body.total_delta_pct),
    modeShare: body && Array.isArray(body.mode_share) ? body.mode_share : [],
    zonesGained: body && body.zones && Array.isArray(body.zones.gained) ? body.zones.gained : [],
    zonesLost: body && body.zones && Array.isArray(body.zones.lost) ? body.zones.lost : [],
    overlapping: !!(body && body.overlapping_days),
    perDay: !!(body && body.per_day),
    truncated: !!(body && body.truncated),
  };
}

export function sortCompare(rows, col, dir = "desc") {
  const sgn = dir === "asc" ? 1 : -1;
  rows.sort((a, b) => {
    const x = a[col];
    const y = b[col];
    let c = typeof x === "number" && typeof y === "number" ? x - y : String(x).localeCompare(String(y));
    if (c !== 0) return c * sgn;
    return String(a.key).localeCompare(String(b.key));
  });
  return rows;
}
