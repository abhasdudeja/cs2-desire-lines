// View 3: the radar chart of one zone. Axes can be the partner zones or the building types, modes, purposes, hours or compass sectors of the other end of the
// zone's trips; the blue polygon is what leaves the zone, the orange one what arrives (shares of that direction's total).
import { h, useState } from "./jsx.js";
import { Dropdown, Seg, Message } from "./widgets.js";
import { CentrePicker } from "./SpiderView.js";
import { selectSpider } from "../lib/views.js";
import { radarGeometry, AXIS_TITLES } from "../lib/radar.js";
import { fmtInt, fmtPct } from "./widgetsFormat.js";

const OUT = "#5aa9ff";
const IN = "#ffb347";
const SIZE = 460;

export default function RadarView({ store, st }) {
  const [hover, setHover] = useState(-1);
  const f = st.filter;
  const sp = st.spider;
  const head = (axes) => (
    <div className="od-row" style={{ marginTop: "4rem" }}>
      <CentrePicker store={store} st={st} />
      <span className="od-lbl" style={{ marginLeft: "10rem" }}>Axes</span>
      <Dropdown
        value={f.radarAxis}
        options={(axes && axes.length ? axes.map((a) => a.key) : Object.keys(AXIS_TITLES)).map((k) => ({ value: k, label: AXIS_TITLES[k] }))}
        onChange={(v) => store.setFilter({ radarAxis: v })}
        width={270}
      />
    </div>
  );
  if (!f.centre) return <div>{head()}<Message title="Pick a centre zone">Choose a zone above.</Message></div>;
  if (sp.error && !sp.body) return <div>{head()}<Message kind="err" title="The radar could not be read">{sp.error}</Message></div>;
  if (!sp.body) return <div>{head()}<Message title="Loading">Reading {f.centre}...</Message></div>;
  if (sp.body.found === false) return <div>{head()}<Message kind="warn" title={"No recorded trips for " + sp.body.zone}>This zone has no trips under the current filters.</Message></div>;
  const view = selectSpider(st);
  const axes = view.axes;
  const axis = axes.find((a) => a.key === f.radarAxis) || axes[0];
  if (!axis) return <div>{head(axes)}<Message kind="warn" title="Nothing to draw">The zone has too few trips for a radar under these filters.</Message></div>;
  const showOut = f.direction !== "in";
  const showIn = f.direction !== "out";
  const series = [];
  if (showOut) series.push({ key: "out", name: "Leaving " + sp.body.zone, color: OUT, values: axis.out });
  if (showIn) series.push({ key: "in", name: "Arriving at " + sp.body.zone, color: IN, values: axis.in });
  const g = radarGeometry(axis.labels, series, SIZE, 4);
  const cur = hover >= 0 ? hover : -1;
  return (
    <div>
      {head(axes)}
      <div className="od-two" style={{ marginTop: "6rem" }}>
        <div className="od-chart">
          {g.degenerate ? (
            <Message kind="warn" title="Too few axes">{"This axis has fewer than three values for " + sp.body.zone + " (" + axis.labels.join(", ") + "). Pick another axis."}</Message>
          ) : (
            <svg className="od-svg" viewBox={`0 0 ${SIZE} ${SIZE}`} preserveAspectRatio="xMidYMid meet" style={{ height: "452rem" }}>
              {g.rings.map((r) => (
                <g key={r.frac}>
                  <polygon points={r.points} fill="none" stroke="#ffffff" strokeOpacity={r.frac === 1 ? 0.35 : 0.14} strokeWidth="1" />
                  <text x={r.labelX} y={r.labelY} style={{ fontSize: "9px", fill: "#8d9bb8" }}>{fmtPct(r.value, r.value < 0.1 ? 1 : 0)}</text>
                </g>
              ))}
              {g.axes.map((a) => (
                <g key={a.i} onMouseEnter={() => setHover(a.i)} onMouseLeave={() => setHover(-1)}>
                  <line x1={g.cx} y1={g.cy} x2={a.x} y2={a.y} stroke="#ffffff" strokeOpacity={cur === a.i ? 0.7 : 0.18} strokeWidth="1" />
                  <text x={a.lx} y={a.ly} textAnchor={a.anchor} style={{ fontSize: "11.5px", fontWeight: cur === a.i ? 700 : 400 }}>{a.label}</text>
                </g>
              ))}
              {g.polygons.map((p) => (
                <g key={p.key}>
                  <polygon points={p.points} fill={p.color} fillOpacity="0.25" stroke={p.color} strokeWidth="2.2" strokeLinejoin="round" />
                  {p.dots.map((d, i) => (
                    <circle key={i} cx={d.x} cy={d.y} r={cur === i ? 5 : 3} fill={p.color} stroke="#0a0f1c" strokeWidth="1" />
                  ))}
                </g>
              ))}
            </svg>
          )}
          <div className="od-legend">
            {series.map((s) => (
              <div key={s.key}>
                <span className="od-dot" style={{ background: s.color }} />
                {s.name}
              </div>
            ))}
          </div>
          <div className="od-hover">
            {cur >= 0 && axis.labels[cur] !== undefined ? (
              <span>
                <b>{axis.labels[cur]}</b>
                {": leaving " + fmtPct(axis.out[cur] || 0) + " (" + fmtInt(axis.outN[cur] || 0) + "), arriving " + fmtPct(axis.in[cur] || 0) + " (" + fmtInt(axis.inN[cur] || 0) + ")"}
              </span>
            ) : (
              <span className="od-small">{AXIS_TITLES[axis.key] + ". Each corner is a share of all trips leaving / arriving at " + sp.body.zone + " under the current filters. Hover an axis for the numbers."}</span>
            )}
          </div>
        </div>
        <div className="od-list">
          <div className="od-h3" style={{ marginTop: 0 }}>{AXIS_TITLES[axis.key]}</div>
          {axis.labels.map((l, i) => (
            <div key={l + i} className={"od-li" + (cur === i ? " hl" : "")} onMouseEnter={() => setHover(i)} onMouseLeave={() => setHover(-1)}>
              <span className="nm">{l}</span>
              <span className="v" style={{ color: OUT }}>{fmtPct(axis.out[i] || 0, 1)}</span>
              <span className="v" style={{ color: IN }}>{fmtPct(axis.in[i] || 0, 1)}</span>
            </div>
          ))}
          <div className="od-small" style={{ padding: "6rem" }}>{"Totals: out " + fmtInt(sp.body.centre.total_out) + ", in " + fmtInt(sp.body.centre.total_in) + ", inside " + fmtInt(sp.body.centre.internal)}</div>
        </div>
      </div>
    </div>
  );
}
