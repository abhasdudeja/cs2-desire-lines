// Radar (spider-web) chart data and geometry. Pure.
import { typeLabel, modeLabel, purposeLabel, shortName } from "./format.js";
import { t } from "./i18n.js";

export const AXIS_KEYS = ["typology", "modes", "purposes", "time_of_day", "compass", "partners"];
const COMPASS = ["N", "NE", "E", "SE", "S", "SW", "W", "NW"];

/** The title of a radar axis ("Axis.typology" ...) in the active language. */
export function axisTitle(key) {
  return t("Axis." + key);
}

const n = (v) => (Number.isFinite(Number(v)) ? Number(v) : 0);

function labelFor(key, l) {
  if (key === "typology") return typeLabel(l);
  if (key === "modes") return modeLabel(l);
  if (key === "purposes") return purposeLabel(l);
  if (key === "compass" && COMPASS.includes(l)) return t("Compass." + l);
  return String(l);
}

/**
 * Axes available for one zone of an od_spider body: [{ key, title, labels, out, in, outN, inN }] where out / in are shares (0..1) of the zone's outgoing / incoming
 * value. "partners" is built from the partner lists (value / total of the direction). Axes without data are left out.
 */
export function radarAxes(body, zone, maxPartners = 8) {
  const out = [];
  const block = body && body.radar && body.radar[zone];
  const axes = block && block.axes ? block.axes : {};
  for (const key of AXIS_KEYS) {
    if (key === "partners") continue;
    const a = axes[key];
    if (!a || !Array.isArray(a.labels) || !a.labels.length) continue;
    const o = (a.out || []).map(n);
    const i = (a.in || []).map(n);
    if (o.every((v) => v === 0) && i.every((v) => v === 0)) continue;
    out.push({ key, title: axisTitle(key), labels: a.labels.map((l) => labelFor(key, l)), out: o, in: i, outN: (a.out_n || []).map(n), inN: (a.in_n || []).map(n) });
  }
  const pa = partnerAxis(body, maxPartners);
  if (pa) out.push(pa);
  return out;
}

export function partnerAxis(body, maxPartners = 8) {
  const centre = body && body.centre;
  if (!centre) return null;
  const outP = (body.out || []).filter((p) => p.zone !== "(others)");
  const inP = (body.in || []).filter((p) => p.zone !== "(others)");
  const names = new Map();
  for (const p of outP) names.set(p.zone, (names.get(p.zone) || 0) + n(p.value));
  for (const p of inP) names.set(p.zone, (names.get(p.zone) || 0) + n(p.value));
  const top = [...names.entries()].sort((a, b) => b[1] - a[1]).slice(0, maxPartners).map((e) => e[0]);
  if (top.length < 3) return null;
  const totOut = n(centre.total_out);
  const totIn = n(centre.total_in);
  const val = (list, z) => {
    const p = list.find((q) => q.zone === z);
    return p ? n(p.value) : 0;
  };
  const outN = top.map((z) => val(outP, z));
  const inN = top.map((z) => val(inP, z));
  return {
    key: "partners",
    title: axisTitle("partners"),
    labels: top.map((z) => shortName(z, 14)),
    out: outN.map((v) => (totOut > 0 ? v / totOut : 0)),
    in: inN.map((v) => (totIn > 0 ? v / totIn : 0)),
    outN,
    inN,
  };
}

function niceMax(v) {
  if (v <= 0) return 0.1;
  const steps = [0.02, 0.05, 0.1, 0.15, 0.2, 0.25, 0.3, 0.4, 0.5, 0.6, 0.75, 1];
  for (const s of steps) if (v <= s) return s;
  return 1;
}

/**
 * Geometry of a radar: labels (>= 3), series [{ key, name, color, values }] in the same units (shares), size of the square SVG, number of rings. Axis 0 points up,
 * the others follow clockwise. Returns { cx, cy, R, max, axes, rings, polygons, degenerate }.
 */
export function radarGeometry(labels, series, size = 440, ringCount = 4) {
  const count = labels.length;
  const cx = size / 2;
  const cy = size / 2;
  const R = size / 2 - 96; // leaves about 80 rem at each side for the axis labels
  if (count < 3) return { cx, cy, R, max: 0, axes: [], rings: [], polygons: [], degenerate: true };
  let peak = 0;
  for (const s of series) for (const v of s.values) peak = Math.max(peak, n(v));
  const max = niceMax(peak);
  const ang = (i) => -Math.PI / 2 + (2 * Math.PI * i) / count;
  const pt = (i, frac) => [cx + Math.cos(ang(i)) * R * frac, cy + Math.sin(ang(i)) * R * frac];
  const axes = labels.map((label, i) => {
    const [x, y] = pt(i, 1);
    const [lx, ly] = pt(i, 1.12);
    const c = Math.cos(ang(i));
    const anchor = Math.abs(c) < 0.2 ? "middle" : c > 0 ? "start" : "end";
    return { i, label, x, y, lx, ly: ly + (Math.sin(ang(i)) > 0.5 ? 8 : Math.sin(ang(i)) < -0.5 ? -2 : 4), anchor };
  });
  const rings = [];
  for (let k = 1; k <= ringCount; k++) {
    const f = k / ringCount;
    const pts = labels.map((_, i) => pt(i, f).map((v) => v.toFixed(1)).join(",")).join(" ");
    rings.push({ frac: f, value: max * f, points: pts, labelX: cx + 3, labelY: cy - R * f - 2 });
  }
  const polygons = series.map((s) => {
    const dots = s.values.map((v, i) => {
      const frac = Math.min(1, n(v) / max);
      const [x, y] = pt(i, frac);
      return { x, y, v: n(v), label: labels[i] };
    });
    return { key: s.key, name: s.name, color: s.color, points: dots.map((d) => d.x.toFixed(1) + "," + d.y.toFixed(1)).join(" "), dots };
  });
  return { cx, cy, R, max, axes, rings, polygons, degenerate: false };
}
