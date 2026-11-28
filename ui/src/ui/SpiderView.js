// View 2: the spider / desire-line chart. Zones are nodes at their map centroids; the line width is the trips and the colour the dominant mode (a thick line
// is drawn as parallel strands, one per mode). Click a node or a list row to make that zone the centre.
import { h, useState } from "./jsx.js";
import { Dropdown, Seg, Check, ModeLegend, ModeBar, Message } from "./widgets.js";
import { layoutSpider } from "../lib/spiderLayout.js";
import { selectSpider } from "../lib/views.js";
import { modeEntries } from "../lib/aggregate.js";
import { fmtInt, fmtPct, cap, modeColor } from "./widgetsFormat.js";

const W = 640;
const H = 560;

export function CentrePicker({ store, st }) {
  const zones = st.catalog.zones.map((z) => ({ value: z.zone, label: z.zone }));
  return (
    <div className="od-row">
      <span className="od-lbl">Centre zone</span>
      <Dropdown value={st.filter.centre} options={zones} onChange={(v) => store.setCentre(v)} width={190} placeholder="choose a zone" />
    </div>
  );
}

function ArrowHead({ x, y, ux, uy, color, size = 9 }) {
  const bx = x - ux * size, by = y - uy * size;
  const px = -uy * size * 0.55, py = ux * size * 0.55;
  return <polygon points={`${x},${y} ${bx + px},${by + py} ${bx - px},${by - py}`} fill={color} stroke="#0a0f1c" strokeWidth="0.8" />;
}

export default function SpiderView({ store, st }) {
  const [hover, setHover] = useState(null);
  const [showAll, setShowAll] = useState(false);
  const f = st.filter;
  const sp = st.spider;
  const head = (
    <div className="od-row" style={{ marginTop: "4rem" }}>
      <CentrePicker store={store} st={st} />
      <span className="od-spacer" />
      <Seg value={f.direction} onChange={(v) => store.setFilter({ direction: v })} options={[{ value: "out", label: "Out" }, { value: "in", label: "In" }, { value: "both", label: "Both" }]} />
      <Check on={showAll} label="Show all zones" onChange={setShowAll} />
    </div>
  );
  if (!f.centre) return <div>{head}<Message title="Pick a centre zone">Choose a zone above, or click an origin or destination in the table.</Message></div>;
  if (sp.error && !sp.body) return <div>{head}<Message kind="err" title="The spider could not be read">{sp.error}</Message></div>;
  if (!sp.body) return <div>{head}<Message title="Loading">Reading partners of {f.centre}...</Message></div>;
  const view = selectSpider(st);
  if (sp.body.found === false)
    return (
      <div>
        {head}
        <Message kind="warn" title={"No recorded trips for " + sp.body.zone}>
          {sp.body.similar && sp.body.similar.length ? "Similar zones: " + sp.body.similar.join(", ") + ". " : ""}
          This zone has no trips under the current filters (day, time, types). Try another zone or loosen the filters.
        </Message>
      </div>
    );
  const lay = layoutSpider(sp.body, { width: W, height: H, direction: f.direction, showAll, catalog: st.catalog.zones });
  const centre = sp.body.centre;
  const dirVal = f.direction === "out" ? centre.total_out : f.direction === "in" ? centre.total_in : centre.total_out + centre.total_in;
  const unit = f.measure === "trips" ? "trips" : f.measure === "est" ? "est. trips" : "passengers";
  const hp = hover ? view.partners.find((p) => p.zone === hover) : null;
  return (
    <div>
      {head}
      <div className="od-two" style={{ marginTop: "6rem" }}>
        <div className="od-chart">
          <svg className="od-svg" viewBox={`0 0 ${W} ${H}`} preserveAspectRatio="xMidYMid meet" style={{ height: "466rem" }}>
            {lay.nodes.filter((n) => n.kind === "backdrop").map((n) => (
              <circle key={n.id} cx={n.x} cy={n.y} r={n.r} fill="#56637f" opacity="0.7" />
            ))}
            {lay.edges.map((e) => {
              const dim = hover && hover !== e.zone ? 0.25 : 0.92;
              return (
                <g key={e.id} opacity={dim} onMouseEnter={() => setHover(e.zone)} onMouseLeave={() => setHover(null)} onClick={() => store.setCentre(e.zone)} style={{ cursor: "pointer" }}>
                  {e.strands.map((s, i) => (
                    <line key={i} x1={e.x1 + e.nx * s.offset} y1={e.y1 + e.ny * s.offset} x2={e.x2 + e.nx * s.offset} y2={e.y2 + e.ny * s.offset} stroke={s.color} strokeWidth={Math.max(1, s.width)} strokeLinecap="butt" />
                  ))}
                  {f.direction === "out" ? <ArrowHead x={e.x2} y={e.y2} ux={(e.x2 - e.x1) / Math.hypot(e.x2 - e.x1, e.y2 - e.y1 || 1)} uy={(e.y2 - e.y1) / Math.hypot(e.x2 - e.x1, e.y2 - e.y1 || 1)} color={e.color} /> : null}
                  {f.direction === "in" ? <ArrowHead x={e.x1} y={e.y1} ux={(e.x1 - e.x2) / Math.hypot(e.x2 - e.x1, e.y2 - e.y1 || 1)} uy={(e.y1 - e.y2) / Math.hypot(e.x2 - e.x1, e.y2 - e.y1 || 1)} color={e.color} /> : null}
                  {e.noCoords ? <line x1={e.x1} y1={e.y1} x2={e.x2} y2={e.y2} stroke="#fff" strokeWidth="0.8" strokeDasharray="3 3" opacity="0.6" /> : null}
                </g>
              );
            })}
            {lay.nodes.filter((n) => n.kind === "partner").map((n) => (
              <g key={n.id} onMouseEnter={() => setHover(n.zone)} onMouseLeave={() => setHover(null)} onClick={() => store.setCentre(n.zone)} style={{ cursor: "pointer" }}>
                <circle cx={n.x} cy={n.y} r={n.r} fill={modeColor(n.dominant)} fillOpacity="0.35" stroke={modeColor(n.dominant)} strokeWidth={hover === n.zone ? 3 : 1.6} />
                <text x={n.labelX} y={n.labelY} textAnchor={n.anchor} stroke="#0a0f1c" strokeWidth="3" opacity="0.9">{n.label}</text>
                <text x={n.labelX} y={n.labelY} textAnchor={n.anchor}>{n.label}</text>
              </g>
            ))}
            {lay.centre ? (
              <g>
                <circle cx={lay.centre.x} cy={lay.centre.y} r={lay.centre.r} fill="#ffffff" fillOpacity="0.22" stroke="#ffffff" strokeWidth="2.4" />
                <circle cx={lay.centre.x} cy={lay.centre.y} r="4" fill="#ffffff" />
                <text x={lay.centre.labelX} y={lay.centre.labelY} textAnchor="middle" stroke="#0a0f1c" strokeWidth="3.5" style={{ fontWeight: 700 }}>{lay.centre.label}</text>
                <text x={lay.centre.labelX} y={lay.centre.labelY} textAnchor="middle" style={{ fontWeight: 700 }}>{lay.centre.label}</text>
              </g>
            ) : null}
            {lay.scaleBar ? (
              <g>
                <line x1={lay.scaleBar.x} y1={lay.scaleBar.y} x2={lay.scaleBar.x + lay.scaleBar.px} y2={lay.scaleBar.y} stroke="#9fb0cc" strokeWidth="2" />
                <text x={lay.scaleBar.x} y={lay.scaleBar.y - 5} style={{ fontSize: "11px" }}>{lay.scaleBar.label}</text>
                <text x={W - 10} y={20} textAnchor="end" style={{ fontSize: "11px", fill: "#9fb0cc" }}>{"N ↑"}</text>
              </g>
            ) : null}
            {lay.empty ? <text x={W / 2} y={H / 2} textAnchor="middle">No partner trips under these filters</text> : null}
          </svg>
          <ModeLegend list={["pedestrian", "car", "bus", "taxi", "truck"]} />
          <div className="od-hover">
            {hp ? (
              <div>
                <b>{centre.zone + (f.direction === "in" ? " ← " : f.direction === "out" ? " → " : " ↔ ") + hp.zone}</b>
                {": " + fmtInt(hp.value) + " " + unit + " (" + fmtPct(hp.share) + " of the " + (f.direction === "both" ? "in + out" : f.direction) + " total)"}
                {f.direction === "both" ? " · out " + fmtInt(hp.out) + ", in " + fmtInt(hp.in) : ""}
                <div className="od-small">{modeEntries(hp.modes).map(([m, v, s]) => cap(m) + " " + Math.round(s * 100) + "%").join("   ")}</div>
              </div>
            ) : (
              <span className="od-small">
                {"Line width = " + unit + ", colour = main mode (thick lines are split by mode). Hover a line, click a zone to re-centre. Total " + f.direction + " of " + centre.zone + ": " + fmtInt(dirVal) + " " + unit + (centre.internal ? ", plus " + fmtInt(centre.internal) + " inside the zone" : "") + "."}
              </span>
            )}
          </div>
        </div>
        <div className="od-list">
          <div className="od-h3" style={{ marginTop: 0 }}>{"Top partners of " + centre.zone}</div>
          {view.partners.map((p, i) => (
            <div key={p.zone} className={"od-li" + (hover === p.zone ? " hl" : "")} onMouseEnter={() => setHover(p.zone)} onMouseLeave={() => setHover(null)} onClick={() => store.setCentre(p.zone)}>
              <span className="rk">{i + 1}</span>
              <span className="nm" title={p.zone}>{p.zone}</span>
              <span className="v">{fmtInt(p.value)}</span>
              <span className="p">{fmtPct(p.share)}</span>
              <div style={{ width: "58rem", marginLeft: "6rem" }}><ModeBar modes={p.modes} /></div>
            </div>
          ))}
          {lay.others > 0 ? <div className="od-small" style={{ padding: "6rem" }}>{"+ " + fmtInt(lay.others) + " " + unit + " to the other partners"}</div> : null}
          {sp.body.centre.internal > 0 ? <div className="od-small" style={{ padding: "2rem 6rem" }}>{"Inside the zone: " + fmtInt(sp.body.centre.internal) + " (" + fmtPct(sp.body.centre["self_containment_" + (f.direction === "in" ? "in" : "out")]) + " self-contained)"}</div> : null}
        </div>
      </div>
    </div>
  );
}
