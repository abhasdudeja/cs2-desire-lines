// Geometry of the Grid view. Every cell shows the WHOLE city at the same scale and the same position (a faint dot per zone); only the focus zone (a ring) and its lines change.
// Zones without a map position (outside, unknown) sit on a dock along the right edge of the cell. Pure; the component only draws what this returns. Units are rem (see ui/chartBox.js).
import { modeColor, shortName } from "./format.js";
import { separateLabels } from "./spiderLayout.js";

const MIN_SPAN = 800; // metres: a thin city is not magnified absurdly

/**
 * model: buildGrid(...). opts: width, height (the map box of one cell), pad, dock (width of the off-map dock, used only when the model has off-map zones), maxLabels.
 * Returns { width, height, hasDock, project(x, z) -> { x, y }, dotsFor(cell), layoutCell(cell) }.
 */
export function createGridLayout(model, opts = {}) {
  const width = opts.width || 200;
  const height = opts.height || 130;
  const pad = opts.pad ?? 10;
  const dock = model.hasOffMap ? opts.dock ?? 16 : 0;
  const maxLabels = Number.isFinite(opts.maxLabels) ? opts.maxLabels : 3;
  const availW = width - 2 * pad - dock;
  const availH = height - 2 * pad;
  let { minX, maxX, minZ, maxZ } = model.extent;
  let spanX = maxX - minX;
  let spanZ = maxZ - minZ;
  if (spanX < MIN_SPAN) { const d = (MIN_SPAN - spanX) / 2; minX -= d; maxX += d; spanX = MIN_SPAN; }
  if (spanZ < MIN_SPAN) { const d = (MIN_SPAN - spanZ) / 2; minZ -= d; maxZ += d; spanZ = MIN_SPAN; }
  const scale = Math.min(availW / spanX, availH / spanZ);
  const offX = pad + (availW - spanX * scale) / 2;
  const offY = pad + (availH - spanZ * scale) / 2;
  const project = (x, z) => ({ x: offX + (Number(x) - minX) * scale, y: offY + (maxZ - Number(z)) * scale });
  const dockX = width - pad - dock / 2;
  const maxEdge = Math.max(1, model.maxEdge);
  const lineW = (v) => 1 + 6 * Math.sqrt(Math.max(0, v) / maxEdge); // one scale for every cell
  const dotR = (v) => 2 + 2.5 * Math.sqrt(Math.max(0, v) / maxEdge);

  const backdrop = model.zones.map((z) => ({ zone: z.zone, ...project(z.x, z.z) }));

  function layoutCell(cell) {
    const dockSlots = cell.partners.filter((p) => !p.placed);
    const at = (p, i) => {
      if (p.placed) return project(p.x, p.z);
      const j = dockSlots.indexOf(p);
      return { x: dockX, y: pad + ((j + 1) / (dockSlots.length + 1)) * availH };
    };
    const ring = cell.placed ? project(cell.x, cell.z) : { x: dockX, y: height / 2 };
    const edges = [];
    const dots = [];
    const labels = [];
    cell.partners.forEach((p, i) => {
      const q = at(p, i);
      const dx = q.x - ring.x, dy = q.y - ring.y;
      const len = Math.hypot(dx, dy) || 1;
      const ux = dx / len, uy = dy / len;
      const r = dotR(p.value);
      const w = lineW(p.value);
      edges.push({ id: "e:" + p.zone, zone: p.zone, x1: ring.x + ux * 5, y1: ring.y + uy * 5, x2: q.x - ux * r, y2: q.y - uy * r, width: w, color: modeColor(p.dominant), value: p.value });
      dots.push({ id: "p:" + p.zone, zone: p.zone, x: q.x, y: q.y, r, color: modeColor(p.dominant), offMap: !p.placed });
      if (i < maxLabels) {
        const left = q.x > width * 0.55;
        labels.push({ id: "l:" + p.zone, zone: p.zone, text: shortName(p.zone, 13), x: q.x + (left ? -r - 3 : r + 3), y: q.y + 4, anchor: left ? "end" : "start" });
      }
    });
    separateLabels(labels.filter((l) => l.anchor === "start"), height, 12);
    separateLabels(labels.filter((l) => l.anchor === "end"), height, 12);
    return { ring, edges, dots, labels, empty: cell.partners.length === 0 };
  }

  return { width, height, hasDock: dock > 0, dockX, scale, project, backdrop, layoutCell };
}
