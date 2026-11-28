// View 4: day A against day B (or a day range against another): totals, the biggest gains and losses, mode shift, and the full delta table.
import { h, useState } from "./jsx.js";
import { Message, Kpi, ModeLegend } from "./widgets.js";
import { DayPicker } from "./FilterPanel.js";
import { selectCompare } from "../lib/views.js";
import { fmtInt, fmtPct, fmtDelta, fmtDeltaPct, modeLabel, modeColor } from "./widgetsFormat.js";
import { t } from "./i18nUi.js";
import { localizeDecimal } from "../lib/i18n.js";

function DivBars({ rows, maxAbs, positive }) {
  if (!rows.length) return <div className="od-small" style={{ padding: "6rem" }}>{t("Compare.None")}</div>;
  return (
    <div>
      {rows.map((r) => {
        const w = maxAbs > 0 ? (Math.abs(r.delta) / maxAbs) * 100 : 0;
        return (
          <div className="od-div" key={r.key} title={r.origin + " -> " + r.destination + ": " + r.a + " -> " + r.b}>
            <span className="t">{r.origin === r.destination ? t("Compare.Inside", { ZONE: r.origin }) : r.origin + " → " + r.destination}</span>
            <span className="h">
              <i style={{ left: positive ? "0" : undefined, right: positive ? undefined : "0", width: w + "%", background: positive ? "#46b97a" : "#e0584c" }} />
            </span>
            <span className={"n " + (positive ? "od-pos" : "od-neg")}>{fmtDelta(r.delta)}</span>
          </div>
        );
      })}
    </div>
  );
}

export default function CompareView({ store, st }) {
  const [shown, setShown] = useState(60);
  const f = st.filter;
  const days = st.days.body && Array.isArray(st.days.body.days) ? st.days.body.days : [];
  const currentDay = st.days.body ? st.days.body.current_day : undefined;
  const cmp = st.compare;
  const pickers = (
    <div className="od-row" style={{ marginTop: "4rem", alignItems: "flex-start" }}>
      <div style={{ marginRight: "14rem" }}>
        <DayPicker label={t("Compare.DayA.Label")} value={f.cmpA} onChange={(v) => store.setFilter({ cmpA: v })} days={days} currentDay={currentDay} />
      </div>
      <div style={{ marginRight: "14rem", paddingTop: "18rem" }}>{"→"}</div>
      <div>
        <DayPicker label={t("Compare.DayB.Label")} value={f.cmpB} onChange={(v) => store.setFilter({ cmpB: v })} days={days} currentDay={currentDay} />
      </div>
    </div>
  );
  if (cmp.error && !cmp.body) return <div>{pickers}<Message kind="err" title={t("Compare.Err.Title")}>{cmp.error}</Message></div>;
  if (!cmp.body) return <div>{pickers}<Message title={t("Common.Loading")}>{t("Compare.Loading.Text")}</Message></div>;
  const c = selectCompare(st);
  const sort = st.sort.compare;
  const head = (col, label, num) => (
    <th className={(num ? "num " : "") + (sort.col === col ? "sorted" : "")} onClick={() => store.setSort("compare", col)}>
      {label + (sort.col === col ? (sort.dir === "asc" ? " ▲" : " ▼") : "")}
    </th>
  );
  const warnDays = (cmp.body.a && cmp.body.a.days_with_data === 0) || (cmp.body.b && cmp.body.b.days_with_data === 0);
  return (
    <div>
      {pickers}
      {warnDays ? (
        <Message kind="warn" title={t("Compare.Warn.Title")}>
          {t("Compare.Warn.Text", { SIDE: cmp.body.a.days_with_data === 0 ? "A" : "B" })}
        </Message>
      ) : null}
      <div className="od-kpis" style={{ marginTop: "8rem" }}>
        <Kpi label={t("Compare.Kpi.DayA")} value={fmtInt(c.totalA)} sub={c.perDay ? t("Compare.Kpi.PerDay") : t("Compare.Kpi.Total")} />
        <Kpi label={t("Compare.Kpi.DayB")} value={fmtInt(c.totalB)} sub={c.perDay ? t("Compare.Kpi.PerDay") : t("Compare.Kpi.Total")} />
        <Kpi label={t("Compare.Kpi.Change")} value={fmtDelta(c.totalDelta)} cls={c.totalDelta >= 0 ? "od-pos" : "od-neg"} sub={fmtDeltaPct(c.totalDeltaPct)} />
        <Kpi label={t("Compare.Kpi.Pairs")} value={fmtInt(c.rows.length)} sub={c.truncated ? t("Compare.Kpi.PairsTruncated") : t("Compare.Kpi.PairsAll")} />
      </div>
      {c.overlapping ? <div className="od-small">{t("Compare.Overlap")}</div> : null}
      <div className="od-cols">
        <div>
          <div className="od-h3">{t("Compare.Gains.Title")}</div>
          <DivBars rows={c.gains} maxAbs={c.maxAbs} positive />
        </div>
        <div>
          <div className="od-h3">{t("Compare.Losses.Title")}</div>
          <DivBars rows={c.losses} maxAbs={c.maxAbs} positive={false} />
        </div>
      </div>
      <div className="od-cols">
        <div>
          <div className="od-h3">{t("Compare.ModeShift.Title")}</div>
          {c.modeShare.map((m) => (
            <div className="od-div" key={m.class}>
              <span className="t"><span className="od-dot" style={{ background: modeColor(m.class), float: "left", marginTop: "3rem" }} />{modeLabel(m.class)}</span>
              <span className="h"><i style={{ left: "0", width: m.share_a * 100 + "%", background: modeColor(m.class), opacity: 0.45, height: "50%" }} /><i style={{ left: "0", top: "50%", width: m.share_b * 100 + "%", background: modeColor(m.class) }} /></span>
              <span className={"n " + (m.shift_pp >= 0 ? "od-pos" : "od-neg")}>{t("Format.Pp", { VALUE: (m.shift_pp > 0 ? "+" : "") + localizeDecimal(m.shift_pp.toFixed(1)) })}</span>
            </div>
          ))}
          <div className="od-small">{t("Compare.ModeShift.Note")}</div>
        </div>
        <div>
          <div className="od-h3">{t("Compare.Zones.Title")}</div>
          {c.zonesGained.slice(0, 4).map((z) => (
            <div className="od-div" key={"g" + z.zone}><span className="t">{z.zone}</span><span className="h" /><span className="n od-pos">{fmtDelta(z.delta)}</span></div>
          ))}
          {c.zonesLost.slice(0, 4).map((z) => (
            <div className="od-div" key={"l" + z.zone}><span className="t">{z.zone}</span><span className="h" /><span className="n od-neg">{fmtDelta(z.delta)}</span></div>
          ))}
        </div>
      </div>
      <div className="od-h3">{t("Compare.All.Title")}</div>
      <table className="od-tbl">
        <thead>
          <tr>
            {head("origin", t("Table.Col.Origin"))}
            {head("destination", t("Table.Col.Destination"))}
            {head("a", t("Compare.Col.A"), true)}
            {head("b", t("Compare.Col.B"), true)}
            {head("delta", t("Compare.Col.Change"), true)}
            {head("delta_pct", t("Compare.Col.ChangePct"), true)}
            {head("share_delta_pp", t("Compare.Col.ShareDelta"), true)}
          </tr>
        </thead>
        <tbody>
          {c.rows.slice(0, shown).map((r) => (
            <tr key={r.key}>
              <td><span className="od-link" onClick={() => store.setCentre(r.origin, "spider")}>{r.origin}</span></td>
              <td><span className="od-link" onClick={() => store.setCentre(r.destination, "spider")}>{r.destination}</span></td>
              <td className="num">{fmtInt(r.a)}</td>
              <td className="num">{fmtInt(r.b)}</td>
              <td className={"num " + (r.delta >= 0 ? "od-pos" : "od-neg")}>{fmtDelta(r.delta)}</td>
              <td className={"num " + (r.delta >= 0 ? "od-pos" : "od-neg")}>{fmtDeltaPct(r.delta_pct)}</td>
              <td className="num">{(r.share_delta_pp > 0 ? "+" : "") + localizeDecimal(Number(r.share_delta_pp).toFixed(2))}</td>
            </tr>
          ))}
        </tbody>
      </table>
      {c.rows.length > shown ? <div className="od-btn" style={{ marginTop: "8rem" }} onClick={() => setShown(shown + 100)}>{t("Compare.ShowMore", { HIDDEN: String(c.rows.length - shown) })}</div> : null}
    </div>
  );
}
