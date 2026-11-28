// View 3: the radar chart of one zone. Axes can be the partner zones or the building types, modes, purposes, hours or compass sectors of the other end of the
// zone's trips; the blue polygon is what leaves the zone, the orange one what arrives (shares of that direction's total).
import { h, useState } from "./jsx.js";
import { ChartBox, Lab } from "./chartBox.js";
import { Dropdown, Seg, Message } from "./widgets.js";
import { CentrePicker } from "./SpiderView.js";
import { selectSpider } from "../lib/views.js";
import { radarGeometry, axisTitle, AXIS_KEYS } from "../lib/radar.js";
import { fmtInt, fmtPct } from "./widgetsFormat.js";
import { t } from "./i18nUi.js";

const OUT = "#5aa9ff";
const IN = "#ffb347";
const SIZE = 452; // rem (one SVG unit = one rem, see chartBox.js)

export default function RadarView({ store, st }) {
  const [hover, setHover] = useState(-1);
  const f = st.filter;
  const sp = st.spider;
  const head = (axes) => (
    <div className="od-row" style={{ marginTop: "4rem" }}>
      <CentrePicker store={store} st={st} />
      <span className="od-lbl" style={{ marginLeft: "10rem" }}>{t("Radar.Axes")}</span>
      <Dropdown
        value={f.radarAxis}
        options={(axes && axes.length ? axes.map((a) => a.key) : AXIS_KEYS).map((k) => ({ value: k, label: axisTitle(k) }))}
        onChange={(v) => store.setFilter({ radarAxis: v })}
        width={270}
      />
    </div>
  );
  if (!f.centre) return <div>{head()}<Message title={t("Spider.Pick.Title")}>{t("Radar.Pick.Text")}</Message></div>;
  if (sp.error && !sp.body) return <div>{head()}<Message kind="err" title={t("Radar.Err.Title")}>{sp.error}</Message></div>;
  if (!sp.body) return <div>{head()}<Message title={t("Common.Loading")}>{t("Radar.Loading.Reading", { ZONE: f.centre })}</Message></div>;
  if (sp.body.found === false) return <div>{head()}<Message kind="warn" title={t("Spider.NoTrips.Title", { ZONE: String(sp.body.zone) })}>{t("Radar.NoTrips.Text")}</Message></div>;
  const view = selectSpider(st);
  const axes = view.axes;
  const axis = axes.find((a) => a.key === f.radarAxis) || axes[0];
  if (!axis) return <div>{head(axes)}<Message kind="warn" title={t("Radar.Nothing.Title")}>{t("Radar.Nothing.Text")}</Message></div>;
  const showOut = f.direction !== "in";
  const showIn = f.direction !== "out";
  const series = [];
  if (showOut) series.push({ key: "out", name: t("Radar.Series.Out", { ZONE: String(sp.body.zone) }), color: OUT, values: axis.out });
  if (showIn) series.push({ key: "in", name: t("Radar.Series.In", { ZONE: String(sp.body.zone) }), color: IN, values: axis.in });
  const g = radarGeometry(axis.labels, series, SIZE, 4);
  const cur = hover >= 0 ? hover : -1;
  return (
    <div>
      {head(axes)}
      <div className="od-two" style={{ marginTop: "6rem" }}>
        <div className="od-chart">
          {g.degenerate ? (
            <Message kind="warn" title={t("Radar.TooFew.Title")}>{t("Radar.TooFew.Text", { ZONE: String(sp.body.zone), LABELS: axis.labels.join(", ") })}</Message>
          ) : (
            <ChartBox
              w={SIZE}
              ht={SIZE}
              labels={[
                ...g.rings.map((r) => <Lab key={"r" + r.frac} x={r.labelX} y={r.labelY} text={fmtPct(r.value, r.value < 0.1 ? 1 : 0)} cls="dim" />),
                ...g.axes.map((a) => <Lab key={"a" + a.i} x={a.lx} y={a.ly} anchor={a.anchor} text={a.label} cls={cur === a.i ? "b" : ""} onEnter={() => setHover(a.i)} onLeave={() => setHover(-1)} />),
              ]}
            >
              {g.rings.map((r) => (
                <polygon key={r.frac} points={r.points} fill="none" stroke="#ffffff" strokeOpacity={r.frac === 1 ? 0.35 : 0.14} strokeWidth="1" />
              ))}
              {g.axes.map((a) => (
                <g key={a.i} onMouseEnter={() => setHover(a.i)} onMouseLeave={() => setHover(-1)}>
                  <line x1={g.cx} y1={g.cy} x2={a.x} y2={a.y} stroke="#ffffff" strokeOpacity={cur === a.i ? 0.7 : 0.18} strokeWidth="1" />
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
            </ChartBox>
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
                {t("Radar.Hover", { OUTP: fmtPct(axis.out[cur] || 0), OUTN: fmtInt(axis.outN[cur] || 0), INP: fmtPct(axis.in[cur] || 0), INN: fmtInt(axis.inN[cur] || 0) })}
              </span>
            ) : (
              <span className="od-small">{t("Radar.Help", { TITLE: axisTitle(axis.key), ZONE: String(sp.body.zone) })}</span>
            )}
          </div>
        </div>
        <div className="od-list">
          <div className="od-h3" style={{ marginTop: 0 }}>{axisTitle(axis.key)}</div>
          {axis.labels.map((l, i) => (
            <div key={l + i} className={"od-li" + (cur === i ? " hl" : "")} onMouseEnter={() => setHover(i)} onMouseLeave={() => setHover(-1)}>
              <span className="nm">{l}</span>
              <span className="v" style={{ color: OUT }}>{fmtPct(axis.out[i] || 0, 1)}</span>
              <span className="v" style={{ color: IN }}>{fmtPct(axis.in[i] || 0, 1)}</span>
            </div>
          ))}
          <div className="od-small" style={{ padding: "6rem" }}>{t("Radar.Totals", { OUT: fmtInt(sp.body.centre.total_out), IN: fmtInt(sp.body.centre.total_in), INSIDE: fmtInt(sp.body.centre.internal) })}</div>
        </div>
      </div>
    </div>
  );
}
