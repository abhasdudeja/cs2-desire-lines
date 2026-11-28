import { t } from "./i18n.js";

// Pure logic of the in-world legend card: what to show for the arcs overlay and the road-flow overlay, from the two status objects the C# side publishes. No DOM, no React.

function num(v, d = 0) {
  const n = Number(v);
  return Number.isFinite(n) ? n : d;
}

/** Legend of the arcs overlay, or null when nothing is being drawn. ws = the world store state ({enabled, mode, status}). */
export function arcsLegend(ws) {
  if (!ws || !ws.enabled) return null;
  const st = ws.status;
  if (!st || st.state !== "ok" || !st.legend || !Array.isArray(st.legend.modes) || st.legend.modes.length === 0) return null;
  const total = num(st.legend.total);
  const modes = st.legend.modes.map((m) => ({
    mode: String(m.mode || "other"),
    arcs: num(m.arcs),
    value: num(m.value),
    share: total > 0 ? num(m.value) / total : 0,
  }));
  const pairs = st.mode === "pairs";
  return {
    title: pairs ? t("Legend.Arcs.Pairs") : t("Legend.Arcs.Centre", { ZONE: st.centre || t("Legend.Arcs.CentreFallback") }),
    modes,
    min: num(st.legend.min),
    max: num(st.legend.max),
    total,
    arcs: num(st.arcs),
    note: t("Legend.Arcs.Note"),
  };
}

/** Legend of the road-flow overlay, or null. fv = flowModel.viewStatus(status) plus the raw status (for the filter text). */
export function flowLegend(fv, rawStatus) {
  if (!fv || !fv.known || !fv.settings || !fv.settings.enabled) return null;
  const lg = fv.legend;
  if (!lg || lg.empty || !Array.isArray(lg.stops) || lg.stops.length < 2) return null;
  return {
    title: t("Legend.Flow.Title"),
    subtitle: rawStatus && rawStatus.filter_text ? String(rawStatus.filter_text) : "",
    stops: lg.stops.map((s) => ({ t: s.t, color: s.color })),
    min: lg.min,
    median: lg.median,
    max: lg.max,
    measure: lg.measure || "trips",
    scale: lg.mode === "linear" ? t("Legend.Flow.Linear") : t("Legend.Flow.Sqrt"),
    note: t("Legend.Flow.Note"),
  };
}

/** Everything the card shows; null when both overlays are off (then nothing is mounted on screen). */
export function legendModel(ws, fv, rawFlowStatus) {
  const arcs = arcsLegend(ws);
  const flow = flowLegend(fv, rawFlowStatus);
  if (!arcs && !flow) return null;
  return { arcs, flow };
}
