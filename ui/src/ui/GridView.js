// View: the zone grid (small multiples of the spider). One small map per zone, every map drawn the same way (same layout, same line scale), so zones can be compared at a
// glance. Click a map to open that zone in the Spider tab. The data is the OD table's read with every row asked for (lib/gridModel.js).
import { h, useState } from "./jsx.js";
import { ChartBox, Lab } from "./chartBox.js";
import { Seg, Btn, ModeLegend, Message } from "./widgets.js";
import { createGridLayout } from "../lib/gridLayout.js";
import { selectGrid } from "../lib/views.js";
import { t } from "./i18nUi.js";
import { fmtInt, fmtPct } from "./widgetsFormat.js";

// one cell: 200 rem wide, four of them fit the chart column of the panel (about 860 rem wide)
const CELL_W = 200;
const MAP_H = 124;
const PAGE = 12; // zones shown at first, and added by "Show more"
const LINES = [3, 5, 8];

export default function GridView({ store, st }) {
  const [sort, setSort] = useState("busiest");
  const [lines, setLines] = useState(5);
  const [shown, setShown] = useState(PAGE);
  const f = st.filter;
  const head = (
    <div className="od-row" style={{ marginTop: "4rem" }}>
      <span className="od-lbl">{t("Grid.Dir.Label")}</span>
      <Seg value={f.direction} onChange={(v) => store.setFilter({ direction: v })} options={[{ value: "out", label: t("Direction.Out") }, { value: "in", label: t("Direction.In") }, { value: "both", label: t("Direction.Both") }]} />
      <span className="od-lbl" style={{ marginLeft: "14rem" }}>{t("Grid.Sort.Label")}</span>
      <Seg value={sort} onChange={setSort} options={[{ value: "busiest", label: t("Grid.Sort.Busiest") }, { value: "name", label: t("Grid.Sort.Name") }]} />
      <span className="od-lbl" style={{ marginLeft: "14rem" }}>{t("Grid.Lines.Label")}</span>
      <Seg value={lines} onChange={setLines} options={LINES.map((n) => ({ value: n, label: String(n) }))} />
    </div>
  );
  const m = st.matrix;
  if (m.error && !m.body) return <div>{head}<Message kind="err" title={t("Grid.Err.Title")}>{m.error}</Message></div>;
  if (!m.body || m.purpose !== "grid") return <div>{head}<Message title={t("Common.Loading")}>{t("Grid.Loading")}</Message></div>;
  const model = selectGrid(st, { sort, partners: lines });
  if (!model.cells.length) return <div>{head}<Message title={t("Grid.Empty.Title")}>{t("Grid.Empty.Text")}</Message></div>;
  const lay = createGridLayout(model, { width: CELL_W, height: MAP_H, maxLabels: 3 });
  const cells = model.cells.slice(0, shown);
  const more = model.cells.length - cells.length;
  const unit = t("Unit.Lower." + f.measure);
  return (
    <div>
      {head}
      <div className="od-small" style={{ margin: "6rem 0 2rem 0" }}>{t("Grid.Help", { UNIT: unit })}</div>
      <div className="od-grid">
        {cells.map((c) => {
          const lc = lay.layoutCell(c);
          return (
            <div key={c.zone} className="od-gc" onClick={() => store.setCentre(c.zone, "spider")} title={t("Grid.CellTip", { ZONE: c.zone })}>
              <div className="od-gh">
                <span className="nm">{c.zone}</span>
                <span className="v">{fmtInt(c.total)}</span>
              </div>
              <ChartBox
                w={CELL_W}
                ht={MAP_H}
                labels={lc.labels.map((l) => <Lab key={l.id} x={l.x} y={l.y} anchor={l.anchor} text={l.text} />)}
              >
                {lay.backdrop.map((b) => (b.zone === c.zone ? null : <circle key={"b" + b.zone} cx={b.x} cy={b.y} r="1.6" fill="#56637f" opacity="0.8" />))}
                {lc.edges.map((e) => (
                  <line key={e.id} x1={e.x1} y1={e.y1} x2={e.x2} y2={e.y2} stroke={e.color} strokeWidth={e.width} strokeLinecap="round" opacity="0.9" />
                ))}
                {lc.dots.map((d) => (
                  <circle key={d.id} cx={d.x} cy={d.y} r={d.r} fill={d.color} fillOpacity="0.4" stroke={d.color} strokeWidth="1.2" />
                ))}
                <circle cx={lc.ring.x} cy={lc.ring.y} r="5" fill="#ffffff" fillOpacity="0.25" stroke="#ffffff" strokeWidth="1.6" />
                <circle cx={lc.ring.x} cy={lc.ring.y} r="2" fill="#ffffff" />
                {lay.hasDock ? <line x1={lay.dockX - 8} y1="8" x2={lay.dockX - 8} y2={MAP_H - 8} stroke="#56637f" strokeWidth="1" strokeDasharray="2 3" opacity="0.7" /> : null}
              </ChartBox>
              <div className="od-gf">{c.internal > 0 ? t("Grid.Inside", { PCT: fmtPct(c.selfShare) }) : ""}</div>
            </div>
          );
        })}
      </div>
      {more > 0 ? (
        <div className="od-row" style={{ marginTop: "6rem" }}>
          <Btn small onClick={() => setShown(shown + PAGE)}>{t("Grid.More", { N: String(Math.min(PAGE, more)) })}</Btn>
          <span className="od-small" style={{ marginLeft: "8rem" }}>{t("Grid.Hidden", { N: String(more) })}</span>
        </div>
      ) : null}
      <ModeLegend list={["pedestrian", "car", "bus", "taxi", "truck"]} />
      {lay.hasDock ? <div className="od-small">{t("Grid.Dock")}</div> : null}
      {model.unknownTrips > 0 ? <div className="od-small">{t("Grid.Unknown", { N: fmtInt(model.unknownTrips), UNIT: unit })}</div> : null}
      {model.truncated ? <div className="od-small od-neg">{t("Grid.Truncated")}</div> : null}
    </div>
  );
}
