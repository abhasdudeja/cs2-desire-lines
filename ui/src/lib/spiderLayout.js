// Layout of the spider (desire-line) chart: zones as nodes at their map centroids, weighted lines from the centre zone to its partners. Pure geometry; the
// React component only draws what this returns.
import { modeColor, shortName } from "./format.js";
import { modeEntries } from "./aggregate.js";
import { t, localizeDecimal } from "./i18n.js";

const OTHERS = "(others)";

const n = (v, d = 0) => (Number.isFinite(Number(v)) ? Number(v) : d);
const hasXY = (z) => z && Number.isFinite(Number(z.x)) && Number.isFinite(Number(z.z)) && z.x !== null && z.z !== null;

/** Merges the out and in partner lists of a spider body into one list by zone: { zone, x, z, kind, value, out, in, modes, dominant, share }. */
export function mergePartners(body, direction = "both") {
  const by = new Map();
  const add = (list, dir) => {
    if (!Array.isArray(list)) return;
    for (const p of list) {
      if (!p || p.zone === OTHERS) continue;
      let m = by.get(p.zone);
      if (!m) {
        m = { zone: p.zone, kind: p.kind, x: p.x, z: p.z, out: 0, in: 0, value: 0, modes: {}, distance_m: p.distance_m, bearing_deg: p.bearing_deg };
        by.set(p.zone, m);
      }
      const v = n(p.value !== undefined ? p.value : p.trips);
      m[dir] += v;
      m.value += v;
      if (p.modes) for (const [k, val] of Object.entries(p.modes)) m.modes[k] = (m.modes[k] || 0) + n(val);
    }
  };
  if (direction === "out" || direction === "both") add(body && body.out, "out");
  if (direction === "in" || direction === "both") add(body && body.in, "in");
  const centre = body && body.centre ? body.centre : null;
  const denom = centre ? (direction === "out" ? n(centre.total_out) : direction === "in" ? n(centre.total_in) : n(centre.total_out) + n(centre.total_in)) : 0;
  const list = [...by.values()];
  for (const m of list) {
    const e = modeEntries(m.modes);
    m.dominant = e.length ? e[0][0] : "other";
    m.share = denom > 0 ? m.value / denom : 0;
  }
  list.sort((a, b) => b.value - a.value || a.zone.localeCompare(b.zone));
  return list;
}

function others(body, direction) {
  let v = 0;
  const pick = (list) => {
    if (!Array.isArray(list)) return;
    for (const p of list) if (p && p.zone === OTHERS) v += n(p.value !== undefined ? p.value : p.trips);
  };
  if (direction !== "in") pick(body && body.out);
  if (direction !== "out") pick(body && body.in);
  return v;
}

function niceLength(maxMetres) {
  const steps = [100, 200, 250, 500, 1000, 2000, 2500, 5000, 10000, 20000];
  let best = steps[0];
  for (const s of steps) if (s <= maxMetres) best = s;
  return best;
}

/** Strands of one line: parallel strokes, one per mode whose share is at least 6 percent, widths proportional to the share of the line width. */
export function strands(modes, width) {
  const entries = modeEntries(modes);
  if (!entries.length) return [{ mode: "other", color: modeColor("other"), offset: 0, width }];
  if (width < 5 || entries.length === 1) return [{ mode: entries[0][0], color: modeColor(entries[0][0]), offset: 0, width }];
  const kept = entries.filter((e) => e[2] >= 0.06);
  const sum = kept.reduce((s, e) => s + e[2], 0);
  let pos = -width / 2;
  const out = [];
  for (const [mode, , share] of kept) {
    const w = (share / sum) * width;
    out.push({ mode, color: modeColor(mode), offset: pos + w / 2, width: w });
    pos += w;
  }
  return out;
}

/**
 * body: the od_spider body. opts: width, height (SVG units), direction, showAll (draw every other zone as a faint dot), catalog (zones with x/z for showAll),
 * margin. Returns { width, height, nodes, edges, scaleBar, centre, partners, others, empty }.
 */
export function layoutSpider(body, opts = {}) {
  const width = opts.width || 640;
  const height = opts.height || 560;
  const direction = opts.direction || (body && body.direction) || "both";
  const margin = opts.margin || { l: 70, r: 70, t: 34, b: 44 };
  const centreRaw = body && body.centre;
  if (!body || !centreRaw || body.found === false) return { width, height, nodes: [], edges: [], scaleBar: null, centre: null, partners: [], others: 0, empty: true };
  const partners = mergePartners(body, direction).slice(0, opts.maxPartners || 100);
  const positioned = [];
  const fallback = [];
  const centreHas = hasXY(centreRaw);
  const cx = centreHas ? Number(centreRaw.x) : 0;
  const cz = centreHas ? Number(centreRaw.z) : 0;
  for (const p of partners) (hasXY(p) ? positioned : fallback).push(p);

  // bounding box of everything that is drawn (metres; y is flipped so north is up)
  let minX = cx, maxX = cx, minZ = cz, maxZ = cz;
  const grow = (x, z) => {
    minX = Math.min(minX, x); maxX = Math.max(maxX, x);
    minZ = Math.min(minZ, z); maxZ = Math.max(maxZ, z);
  };
  for (const p of positioned) grow(Number(p.x), Number(p.z));
  const backdrop = [];
  if (opts.showAll && Array.isArray(opts.catalog)) {
    const drawn = new Set([centreRaw.zone, ...partners.map((p) => p.zone)]);
    for (const z of opts.catalog) if (!drawn.has(z.zone) && hasXY(z)) { backdrop.push(z); grow(Number(z.x), Number(z.z)); }
  }
  let spanX = Math.max(maxX - minX, 1);
  let spanZ = Math.max(maxZ - minZ, 1);
  // pad a thin extent so a single partner is not magnified absurdly
  const minSpan = 800;
  if (spanX < minSpan) { const d = (minSpan - spanX) / 2; minX -= d; maxX += d; spanX = minSpan; }
  if (spanZ < minSpan) { const d = (minSpan - spanZ) / 2; minZ -= d; maxZ += d; spanZ = minSpan; }
  const availW = width - margin.l - margin.r;
  const availH = height - margin.t - margin.b;
  const scale = Math.min(availW / spanX, availH / spanZ);
  const offX = margin.l + (availW - spanX * scale) / 2;
  const offY = margin.t + (availH - spanZ * scale) / 2;
  const px = (x) => offX + (x - minX) * scale;
  const py = (z) => offY + (maxZ - z) * scale;

  const ccx = centreHas ? px(cx) : width / 2;
  const ccy = centreHas ? py(cz) : height / 2;
  // partners without coordinates sit on a ring around the centre
  const ringR = Math.min(availW, availH) * 0.38;
  fallback.forEach((p, i) => {
    const a = (2 * Math.PI * i) / Math.max(fallback.length, 1) - Math.PI / 2;
    p._px = ccx + Math.cos(a) * ringR;
    p._py = ccy + Math.sin(a) * ringR;
  });
  for (const p of positioned) { p._px = px(Number(p.x)); p._py = py(Number(p.z)); }

  const maxV = Math.max(1, ...partners.map((p) => p.value));
  const centreValue = direction === "out" ? n(centreRaw.total_out) : direction === "in" ? n(centreRaw.total_in) : n(centreRaw.total_out) + n(centreRaw.total_in);
  const rFor = (v, ref) => 5 + 11 * Math.sqrt(Math.max(0, v) / Math.max(1, ref));
  const nodes = [];
  const edges = [];
  for (const z of backdrop) nodes.push({ id: "bg:" + z.zone, zone: z.zone, x: px(Number(z.x)), y: py(Number(z.z)), r: 3, label: "", kind: "backdrop" });

  const centreNode = { id: "c:" + centreRaw.zone, zone: centreRaw.zone, x: ccx, y: ccy, r: 17, label: shortName(centreRaw.zone, 20), kind: "centre", value: centreValue, labelX: ccx, labelY: ccy - 24, anchor: "middle" };
  const maxLabels = Number.isFinite(opts.maxLabels) ? opts.maxLabels : 10;
  let partnerIndex = -1;
  for (const p of partners) {
    partnerIndex++;
    const x = p._px, y = p._py;
    const w = 2 + 18 * Math.sqrt(p.value / maxV);
    const dx = x - ccx, dy = y - ccy;
    const len = Math.hypot(dx, dy) || 1;
    const r = rFor(p.value, maxV);
    const ux = dx / len, uy = dy / len;
    // line from the rim of the centre node to the rim of the partner node, so the arrow head is visible
    const x1 = ccx + ux * centreNode.r, y1 = ccy + uy * centreNode.r;
    const x2 = x - ux * (r + 1), y2 = y - uy * (r + 1);
    edges.push({
      id: "e:" + p.zone, zone: p.zone, x1, y1, x2, y2, width: w, color: modeColor(p.dominant), mode: p.dominant, value: p.value, out: p.out, in: p.in, share: p.share,
      strands: strands(p.modes, w), nx: -uy, ny: ux, direction: direction === "both" ? (p.out >= p.in ? "out" : "in") : direction, noCoords: !hasXY(p),
    });
    const right = dx >= 0;
    nodes.push({
      id: "p:" + p.zone, zone: p.zone, x, y, r, label: partnerIndex < maxLabels ? shortName(p.zone, 16) : "", kind: "partner", value: p.value, share: p.share, dominant: p.dominant,
      labelX: x + (right ? r + 5 : -r - 5), labelY: y + 4, anchor: right ? "start" : "end",
    });
  }
  separateLabels(nodes.filter((nd) => nd.kind === "partner" && nd.anchor === "start" && nd.label), height);
  separateLabels(nodes.filter((nd) => nd.kind === "partner" && nd.anchor === "end" && nd.label), height);
  nodes.push(centreNode);

  // scale bar
  let scaleBar = null;
  if (scale > 0) {
    const metres = niceLength((width * 0.2) / scale);
    scaleBar = { px: metres * scale, metres, label: metres >= 1000 ? t("Format.Km", { VALUE: localizeDecimal(String(metres / 1000)) }) : t("Format.M", { VALUE: String(metres) }), x: margin.l - 40 < 8 ? 8 : margin.l - 40, y: height - 14 };
  }
  return { width, height, nodes, edges, scaleBar, centre: centreNode, partners, others: others(body, direction), empty: partners.length === 0, scale, centreValue };
}

/** Pushes labels of one side apart vertically so they do not overlap (12 units of line height); keeps them inside the chart. */
export function separateLabels(list, height, lineH = 13) {
  list.sort((a, b) => a.labelY - b.labelY);
  for (let i = 1; i < list.length; i++) {
    if (list[i].labelY - list[i - 1].labelY < lineH) list[i].labelY = list[i - 1].labelY + lineH;
  }
  const over = list.length ? list[list.length - 1].labelY - (height - 6) : 0;
  if (over > 0) {
    for (let i = list.length - 1; i >= 0; i--) {
      const target = i === list.length - 1 ? height - 6 : Math.min(list[i].labelY, list[i + 1].labelY - lineH);
      list[i].labelY = Math.min(list[i].labelY, target);
    }
  }
}
