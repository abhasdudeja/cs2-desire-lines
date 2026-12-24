// View 2: the spider / desire-line chart. Zones are nodes at their map centroids; the line width is the trips and the colour the dominant mode (a thick line
// is drawn as parallel strands, one per mode). Click a node or a list row to make that zone the centre.
import { h, useState } from "./jsx.js";
import { ChartBox, Lab } from "./chartBox.js";
import { ZoneStepper, Dropdown, Seg, Check, ModeLegend, ModeBar, Message } from "./widgets.js";
import { layoutSpider } from "../lib/spiderLayout.js";
import { selectSpider } from "../lib/views.js";
import { modeEntries } from "../lib/aggregate.js";
import { t } from "./i18nUi.js";
import { fmtInt, fmtPct, modeLabel, modeColor } from "./widgetsFormat.js";

// chart size in rem (one SVG unit = one rem, see chartBox.js): the chart column of the panel is about 546 rem wide
const W = 540;
const H = 470;

export function CentrePicker({ store, st }) {
  const zones = st.catalog.zones.map((z) => ({ value: z.zone, label: z.zone }));
  return (
    <div className="od-row">
      <span className="od-lbl">{t("Spider.Centre.Label")}</span>
      <Dropdown value={st.filter.centre} options={zones} onChange={(v) => store.setCentre(v)} width={190} placeholder={t("Spider.Centre.Placeholder")} />
      <ZoneStepper zones={st.catalog.zones} value={st.filter.centre} onChange={(v) => store.setCentre(v)} />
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
      <Seg value={f.direction} onChange={(v) => store.setFilter({ direction: v })} options={[{ value: "out", label: t("Direction.Out") }, { value: "in", label: t("Direction.In") }, { value: "both", label: t("Direction.Both") }]} />
      <Check on={showAll} label={t("Spider.ShowAll")} onChange={setShowAll} />
    </div>
  );
  if (!f.centre) return <div>{head}<Message title={t("Spider.Pick.Title")}>{t("Spider.Pick.Text")}</Message></div>;
  if (sp.error && !sp.body) return <div>{head}<Message kind="err" title={t("Spider.Err.Title")}>{sp.error}</Message></div>;
  if (!sp.body) return <div>{head}<Message title={t("Common.Loading")}>{t("Spider.Loading.Reading", { ZONE: f.centre })}</Message></div>;
  const view = selectSpider(st);
  if (sp.body.found === false)
    return (
      <div>
        {head}
        <Message kind="warn" title={t("Spider.NoTrips.Title", { ZONE: String(sp.body.zone) })}>
          {(sp.body.similar && sp.body.similar.length ? t("Spider.NoTrips.Similar", { LIST: sp.body.similar.join(", ") }) + " " : "") + t("Spider.NoTrips.Hint")}
        </Message>
      </div>
    );
  const lay = layoutSpider(sp.body, { width: W, height: H, direction: f.direction, showAll, catalog: st.catalog.zones, margin: { l: 100, r: 100, t: 36, b: 44 } });
  const centre = sp.body.centre;
  const dirVal = f.direction === "out" ? centre.total_out : f.direction === "in" ? centre.total_in : centre.total_out + centre.total_in;
  const unit = t("Unit.Lower." + f.measure);
  const hp = hover ? view.partners.find((p) => p.zone === hover) : null;
  return (
    <div>
      {head}
      <div className="od-two" style={{ marginTop: "6rem" }}>
        <div className="od-chart">
          <ChartBox
            w={W}
            ht={H}
            labels={[
              ...lay.nodes
                .filter((n) => n.kind === "partner" && n.label)
                .map((n) => <Lab key={"l" + n.id} x={n.labelX} y={n.labelY} anchor={n.anchor} text={n.label} onClick={() => store.setCentre(n.zone)} onEnter={() => setHover(n.zone)} onLeave={() => setHover(null)} />),
              lay.centre ? <Lab key="lc" x={lay.centre.labelX} y={lay.centre.labelY} anchor="middle" text={lay.centre.label} cls="b" /> : null,
              lay.scaleBar ? <Lab key="ls" x={lay.scaleBar.x} y={lay.scaleBar.y - 5} text={lay.scaleBar.label} cls="dim" /> : null,
              lay.scaleBar ? <Lab key="ln" x={W - 24} y={24} anchor="end" text={t("Spider.North")} cls="dim" /> : null,
              lay.empty ? <Lab key="le" x={W / 2} y={H / 2} anchor="middle" text={t("Spider.Empty")} /> : null,
            ]}
          >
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
              </g>
            ))}
            {lay.centre ? (
              <g>
                <circle cx={lay.centre.x} cy={lay.centre.y} r={lay.centre.r} fill="#ffffff" fillOpacity="0.22" stroke="#ffffff" strokeWidth="2.4" />
                <circle cx={lay.centre.x} cy={lay.centre.y} r="4" fill="#ffffff" />
              </g>
            ) : null}
            {lay.scaleBar ? (
              <g>
                <line x1={lay.scaleBar.x} y1={lay.scaleBar.y} x2={lay.scaleBar.x + lay.scaleBar.px} y2={lay.scaleBar.y} stroke="#9fb0cc" strokeWidth="2" />
                <polygon points={`${W - 16},12 ${W - 20},20 ${W - 12},20`} fill="#9fb0cc" />
                <line x1={W - 16} y1="20" x2={W - 16} y2="34" stroke="#9fb0cc" strokeWidth="2" />
              </g>
            ) : null}
          </ChartBox>
          <ModeLegend list={["pedestrian", "car", "bus", "taxi", "truck"]} />
          <div className="od-hover">
            {hp ? (
              <div>
                <b>{centre.zone + (f.direction === "in" ? " <- " : f.direction === "out" ? " -> " : " <-> ") + hp.zone}</b>
                {t("Spider.Hover.Detail", { VALUE: fmtInt(hp.value), UNIT: unit, SHARE: fmtPct(hp.share), DIR: t("Spider.Dir." + f.direction) })}
                {f.direction === "both" ? t("Spider.Hover.Both", { OUT: fmtInt(hp.out), IN: fmtInt(hp.in) }) : ""}
                <div className="od-small">{modeEntries(hp.modes).map(([m, v, s]) => modeLabel(m) + " " + Math.round(s * 100) + "%").join("   ")}</div>
              </div>
            ) : (
              <span className="od-small">
                {t("Spider.Help", { UNIT: unit, DIR: t("Spider.Dir." + f.direction), ZONE: centre.zone, VALUE: fmtInt(dirVal), INSIDE: centre.internal ? t("Spider.Help.Inside", { N: fmtInt(centre.internal) }) : "" })}
              </span>
            )}
          </div>
        </div>
        <div className="od-list">
          <div className="od-h3" style={{ marginTop: 0 }}>{t("Spider.Partners.Title", { ZONE: centre.zone })}</div>
          {view.partners.map((p, i) => (
            <div key={p.zone} className={"od-li" + (hover === p.zone ? " hl" : "")} onMouseEnter={() => setHover(p.zone)} onMouseLeave={() => setHover(null)} onClick={() => store.setCentre(p.zone)}>
              <span className="rk">{i + 1}</span>
              <span className="nm" title={p.zone}>{p.zone}</span>
              <span className="v">{fmtInt(p.value)}</span>
              <span className="p">{fmtPct(p.share)}</span>
              <div style={{ width: "58rem", marginLeft: "6rem" }}><ModeBar modes={p.modes} /></div>
            </div>
          ))}
          {lay.others > 0 ? <div className="od-small" style={{ padding: "6rem" }}>{t("Spider.Others", { N: fmtInt(lay.others), UNIT: unit })}</div> : null}
          {sp.body.centre.internal > 0 ? <div className="od-small" style={{ padding: "2rem 6rem" }}>{t("Spider.Inside", { N: fmtInt(sp.body.centre.internal), PCT: fmtPct(sp.body.centre["self_containment_" + (f.direction === "in" ? "in" : "out")]) })}</div> : null}
        </div>
      </div>
    </div>
  );
}
