// The in-world legend card: a small fixed card on the game screen that explains the colours of the OD overlays while they are on, even with the panel closed.
// Presentational part (LegendCard, props = the model of lib/legend.js) and the container (OverlayLegend) that reads the world store and the road-flow store.
import { h, useState, useEffect } from "./jsx.js";
import { modeColor, modeLabel, fmtInt } from "./widgetsFormat.js";
import { legendModel } from "../lib/legend.js";
import { viewStatus, fmtFlow, flowUnit } from "../lib/flowModel.js";
import { getFlowStore } from "./FlowSection.js";
import { t, useGameLocalization } from "./i18nUi.js";
import { useWorldState } from "./WorldView.js";

const CSS = `
.odl{position:fixed;left:14rem;bottom:150rem;width:276rem;padding:10rem 12rem 10rem 12rem;border-radius:8rem;background:rgba(14,20,34,.88);border:1rem solid rgba(255,255,255,.18);
  color:#e8eefc;font-size:12rem;pointer-events:none;z-index:30}
.odl .odl-sec{margin-bottom:8rem}
.odl .odl-sec:last-child{margin-bottom:0}
.odl .odl-t{font-size:13rem;font-weight:700;margin-bottom:2rem}
.odl .odl-s{font-size:11rem;color:#a9b6d3;margin-bottom:5rem;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
.odl .odl-row{display:flex;flex-direction:row;align-items:center;margin-bottom:3rem}
.odl .odl-dot{width:22rem;height:6rem;border-radius:3rem;margin-right:8rem;flex:0 0 22rem}
.odl .odl-nm{flex:1 1 auto;min-width:0;white-space:nowrap}
.odl .odl-v{flex:0 0 auto;margin-left:8rem;color:#c3cde4;white-space:nowrap}
.odl .odl-nw{white-space:nowrap}
.odl .odl-width{display:flex;flex-direction:row;align-items:center;margin-top:5rem}
.odl .odl-w1{width:34rem;height:2rem;background:#cfd8ee;margin-right:6rem}
.odl .odl-w2{width:34rem;height:9rem;background:#cfd8ee;margin-left:6rem;margin-right:6rem;border-radius:4rem}
.odl .odl-ramp{display:flex;flex-direction:row;height:10rem;border-radius:3rem;overflow:hidden;margin:4rem 0 3rem 0}
.odl .odl-ramp>div{flex:1 1 0;height:100%}
.odl .odl-lab{display:flex;flex-direction:row;justify-content:space-between;color:#c3cde4}
.odl .odl-n{font-size:11rem;color:#a9b6d3;margin-top:4rem}
`;

let injected = false;
function injectCss() {
  if (injected || typeof document === "undefined") return;
  try {
    const el = document.createElement("style");
    el.id = "cs2od-legend-css";
    el.textContent = CSS;
    (document.head || document.documentElement).appendChild(el);
    injected = true;
  } catch (e) {
    /* the card is cosmetic */
  }
}

function ArcsBlock({ a }) {
  return (
    <div className="odl-sec">
      <div className="odl-t">{a.title}</div>
      {a.modes.slice(0, 6).map((m) => (
        <div className="odl-row" key={m.mode}>
          <div className="odl-dot" style={{ background: modeColor(m.mode) }} />
          <div className="odl-nm">{modeLabel(m.mode)}</div>
          <div className="odl-v">{t("Legend.Arcs.ModeLine", { PCT: String(Math.round(m.share * 100)), COUNT: m.arcs })}</div>
        </div>
      ))}
      <div className="odl-width">
        <div className="odl-w1" />
        <div className="odl-nw">{fmtInt(Math.round(a.min))}</div>
        <div className="odl-w2" />
        <div className="odl-nw">{t("Legend.Arcs.MaxTrips", { N: fmtInt(Math.round(a.max)) })}</div>
      </div>
      <div className="odl-n">{a.note}</div>
    </div>
  );
}

function FlowBlock({ f }) {
  return (
    <div className="odl-sec">
      <div className="odl-t">{f.title}</div>
      {f.subtitle ? <div className="odl-s">{f.subtitle}</div> : null}
      <div className="odl-ramp">
        {f.stops.map((s, i) => (
          <div key={i} style={{ background: s.color }} />
        ))}
      </div>
      <div className="odl-lab">
        <div className="odl-nw">{fmtFlow(f.min)}</div>
        <div className="odl-nw">{fmtFlow(f.median)}</div>
        <div className="odl-nw">{fmtFlow(f.max) + " " + flowUnit(f.measure)}</div>
      </div>
      <div className="odl-n">{t("Legend.Flow.NoteScale", { NOTE: f.note, SCALE: f.scale })}</div>
    </div>
  );
}

/** The card for a legend model ({arcs, flow}); null renders nothing. */
export function LegendCard({ model }) {
  injectCss();
  if (!model) return null;
  return (
    <div className="odl">
      {model.arcs ? <ArcsBlock a={model.arcs} /> : null}
      {model.flow ? <FlowBlock f={model.flow} /> : null}
    </div>
  );
}

function useFlowStatus(flow) {
  const [s, setS] = useState(flow ? flow.getState() : null);
  useEffect(() => {
    if (!flow) return undefined;
    const off = flow.subscribe(setS);
    setS(flow.getState());
    return off;
  }, [flow]);
  return s;
}

/** Container: world store (arcs) + the road-flow store; the card is on screen only while at least one overlay is drawing. Never throws. */
export function OverlayLegend({ world }) {
  useGameLocalization();
  const ws = useWorldState(world || null);
  let flow = null;
  try {
    flow = getFlowStore();
  } catch (e) {
    flow = null;
  }
  const fs = useFlowStatus(flow);
  let model = null;
  try {
    const raw = fs && fs.status ? fs.status : null;
    model = legendModel(ws, raw ? viewStatus(raw) : null, raw);
  } catch (e) {
    model = null;
  }
  return <LegendCard model={model} />;
}

export default OverlayLegend;
