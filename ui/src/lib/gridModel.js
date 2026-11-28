// The data of the Grid view (small multiples of the spider): one small map per zone, all drawn the same way. Built from the od_matrix body (the same read as the OD table,
// with every row asked for), so no extra server read. Pure.
import { modeEntries } from "./aggregate.js";

const num = (v) => (Number.isFinite(Number(v)) ? Number(v) : 0);
const hasXY = (z) => !!z && z.x !== null && z.x !== undefined && z.z !== null && z.z !== undefined && Number.isFinite(Number(z.x)) && Number.isFinite(Number(z.z));
const UNKNOWN = "?";

export const GRID_SORTS = ["busiest", "name"];

/**
 * body: an od_matrix body (rows: origin, destination, class, value; zones: zone, x, z, kind).
 * opts: direction (out | in | both), sort (busiest | name), partners (lines per zone, default 5; 0 = keep all, used by the export).
 * Returns { cells, zones, maxEdge, extent, hasOffMap, unknownTrips, truncated, total }:
 *   cells   every zone with trips, in the order asked for: { zone, kind, x, z, placed, out, in, internal, total, selfShare, partners: [{ zone, x, z, placed, value, out, in, modes, dominant }], partnerCount, others }
 *   zones   every zone that has a map position { zone, x, z } (the faint dots behind the lines)
 *   maxEdge the biggest partner value of ALL cells: one width scale for every cell, so a quiet zone looks quiet
 *   extent  { minX, maxX, minZ, maxZ } of the placed zones (metres)
 */
export function buildGrid(body, opts = {}) {
  const direction = opts.direction === "out" || opts.direction === "in" ? opts.direction : "both";
  const keep = opts.partners === 0 ? Infinity : Number.isFinite(opts.partners) ? Math.max(1, opts.partners) : 5;
  const rows = body && Array.isArray(body.rows) ? body.rows : [];
  const pos = new Map();
  for (const z of body && Array.isArray(body.zones) ? body.zones : []) if (z && typeof z.zone === "string") pos.set(z.zone, z);

  const cells = new Map();
  const cellOf = (name) => {
    let c = cells.get(name);
    if (!c) {
      const p = pos.get(name);
      c = { zone: name, kind: (p && p.kind) || "district", x: p ? p.x : null, z: p ? p.z : null, placed: hasXY(p), out: 0, in: 0, internal: 0, partnerMap: new Map() };
      cells.set(name, c);
    }
    return c;
  };
  const partnerOf = (c, name) => {
    let p = c.partnerMap.get(name);
    if (!p) {
      const q = pos.get(name);
      p = { zone: name, x: q ? q.x : null, z: q ? q.z : null, placed: hasXY(q), out: 0, in: 0, value: 0, modes: {} };
      c.partnerMap.set(name, p);
    }
    return p;
  };

  let total = 0;
  let unknownTrips = 0;
  for (const r of rows) {
    const o = r && r.origin;
    const d = r && r.destination;
    if (typeof o !== "string" || typeof d !== "string") continue;
    const v = num(r.value !== undefined ? r.value : r.trips);
    if (v <= 0) continue;
    if (o === UNKNOWN || d === UNKNOWN) {
      unknownTrips += v;
      continue;
    }
    total += v;
    const cls = r.class === undefined || r.class === null ? "other" : String(r.class);
    const oc = cellOf(o);
    if (o === d) {
      oc.internal += v;
      continue;
    }
    const dc = cellOf(d);
    oc.out += v;
    dc.in += v;
    const a = partnerOf(oc, d);
    a.out += v;
    a.modes[cls] = (a.modes[cls] || 0) + v;
    const b = partnerOf(dc, o);
    b.in += v;
    b.modes[cls] = (b.modes[cls] || 0) + v;
  }

  let maxEdge = 1;
  const list = [];
  for (const c of cells.values()) {
    const all = [...c.partnerMap.values()];
    for (const p of all) {
      p.value = direction === "out" ? p.out : direction === "in" ? p.in : p.out + p.in;
      const e = modeEntries(p.modes);
      p.dominant = e.length ? e[0][0] : "other";
    }
    const used = all.filter((p) => p.value > 0).sort((a, b) => b.value - a.value || a.zone.localeCompare(b.zone));
    for (const p of used) maxEdge = Math.max(maxEdge, p.value);
    const cellTotal = direction === "out" ? c.out : direction === "in" ? c.in : c.out + c.in;
    if (cellTotal <= 0 && c.internal <= 0) continue;
    const shown = used.slice(0, keep);
    const rest = used.slice(shown.length).reduce((s, p) => s + p.value, 0);
    const own = direction === "in" ? c.in : c.out;
    list.push({
      zone: c.zone, kind: c.kind, x: c.x, z: c.z, placed: c.placed, out: c.out, in: c.in, internal: c.internal, total: cellTotal,
      selfShare: c.internal + own > 0 ? c.internal / (c.internal + own) : 0,
      partners: shown, partnerCount: used.length, others: rest,
    });
  }
  if (opts.sort === "name") list.sort((a, b) => a.zone.localeCompare(b.zone));
  else list.sort((a, b) => b.total - a.total || b.internal - a.internal || a.zone.localeCompare(b.zone));

  const zones = [];
  let minX = Infinity, maxX = -Infinity, minZ = Infinity, maxZ = -Infinity;
  let hasOffMap = false;
  for (const c of cells.values()) {
    if (c.placed) {
      zones.push({ zone: c.zone, x: Number(c.x), z: Number(c.z) });
      minX = Math.min(minX, Number(c.x)); maxX = Math.max(maxX, Number(c.x));
      minZ = Math.min(minZ, Number(c.z)); maxZ = Math.max(maxZ, Number(c.z));
    } else {
      hasOffMap = true;
    }
  }
  zones.sort((a, b) => a.zone.localeCompare(b.zone));
  const extent = zones.length ? { minX, maxX, minZ, maxZ } : { minX: 0, maxX: 0, minZ: 0, maxZ: 0 };
  return { cells: list, zones, maxEdge, extent, hasOffMap, unknownTrips, truncated: !!(body && body.truncated), total };
}

/** The rows of the Grid export: one per zone and partner (all partners, not just the lines drawn), with the mode split. */
export function gridExportRows(body, direction) {
  const model = buildGrid(body, { direction, partners: 0 });
  const out = [];
  for (const c of model.cells) {
    for (const p of c.partners) out.push({ zone: c.zone, partner: p.zone, value: p.value, out: p.out, in: p.in, dominant: p.dominant, modes: p.modes });
  }
  return out;
}
