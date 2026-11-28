// View 1: the ranked OD table (sortable; trips, share, mode split).
import { h, useState } from "./jsx.js";
import { Chip, ModeBar, ModeLegend, ShareBar, Message } from "./widgets.js";
import { t } from "./i18nUi.js";
import { selectTable } from "../lib/views.js";
import { fmtInt, fmtPct, modeLabel, purposeLabel, modeColor, typeLabel, SLICE_LABELS } from "./widgetsFormat.js";
import { toggled, GROUP_DIMS } from "../lib/filters.js";

const dimTitle = (dim) => t("Table.Dim." + dim);

function dimText(dim, v) {
  if (v === "" || v === undefined) return "-";
  if (dim === "o_type" || dim === "d_type") return typeLabel(v);
  if (dim === "slice") return SLICE_LABELS[Number(v)] || v;
  if (dim === "purpose") return purposeLabel(v);
  return v;
}

export default function TableView({ store, st }) {
  const [shown, setShown] = useState(150);
  const f = st.filter;
  const m = st.matrix;
  if (m.error && !m.body) return <Message kind="err" title={t("Table.Err.Title")}>{m.error}</Message>;
  if (!m.body) return <Message title={t("Common.Loading")}>{m.loading ? t("Table.Loading.Reading") : t("Table.Loading.Hint")}</Message>;
  const tbl = selectTable(st);
  const sort = st.sort.table;
  const head = (col, label, num) => (
    <th className={(num ? "num " : "") + (sort.col === col ? "sorted" : "")} onClick={() => store.setSort("table", col)}>
      {label + (sort.col === col ? (sort.dir === "asc" ? " ▲" : " ▼") : "")}
    </th>
  );
  const unit = t("Unit.Col." + f.measure);
  const rows = tbl.rows.slice(0, shown);
  let maxShare = 0.0001;
  for (const r of tbl.rows) if (r.share > maxShare) maxShare = r.share;
  return (
    <div>
      <div className="od-row" style={{ margin: "2rem 0 8rem 0" }}>
        <span className="od-lbl">{t("Table.SplitBy")}</span>
        {GROUP_DIMS.map((g) => (
          <Chip key={g} label={dimTitle(g)} on={f.groupBy.includes(g)} onClick={() => store.setFilter({ groupBy: toggled(f.groupBy, g) })} />
        ))}
        <span className="od-spacer" />
        <ModeLegend modes={tbl.modes} />
      </div>
      {tbl.count === 0 ? (
        <Message kind="warn" title={t("Table.Empty.Title")}>
          {(m.body.totals && m.body.totals.trips === 0 && (m.body.request.missing_days || []).length
            ? t("Table.Empty.Missing", { DAYS: m.body.request.missing_days.join(", ") }) + " "
            : "") + t("Table.Empty.Hint")}
        </Message>
      ) : (
        <table className="od-tbl">
          <thead>
            <tr>
              <th>{t("Table.Col.Rank")}</th>
              {head("origin", t("Table.Col.Origin"))}
              {head("destination", t("Table.Col.Destination"))}
              {f.groupBy.map((g) => head(g, dimTitle(g)))}
              {head("value", unit, true)}
              {head("share", t("Table.Col.Share"))}
              <th>{t("Table.Col.ModeSplit")}</th>
              {head("dominant", t("Table.Col.MainMode"))}
            </tr>
          </thead>
          <tbody>
            {rows.map((r, i) => (
              <tr key={r.key}>
                <td className="od-small">{i + 1}</td>
                <td>
                  <span className="od-link" onClick={() => store.setCentre(r.origin, "spider")} title={t("Table.LinkTip")}>
                    {r.origin}
                  </span>
                </td>
                <td>
                  <span className="od-link" onClick={() => store.setCentre(r.destination, "spider")} title={t("Table.LinkTip")}>
                    {r.destination}
                  </span>
                </td>
                {f.groupBy.map((g) => (
                  <td key={g}>{dimText(g, r.dims[g])}</td>
                ))}
                <td className="num">{fmtInt(r.value)}</td>
                <td>
                  <ShareBar share={r.share / maxShare} text={fmtPct(r.share)} />
                </td>
                <td>
                  <ModeBar modes={r.modes} />
                </td>
                <td>
                  <span className="od-dot" style={{ background: modeColor(r.dominant), float: "left", marginTop: "3rem" }} />
                  {modeLabel(r.dominant)}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      <div className="od-row" style={{ marginTop: "8rem" }}>
        {tbl.rows.length > shown ? (
          <div className="od-btn" onClick={() => setShown(shown + 200)}>
            {t("Table.ShowMore", { SHOWN: String(Math.min(200, tbl.rows.length - shown)), HIDDEN: String(tbl.rows.length - shown) })}
          </div>
        ) : null}
        {tbl.truncated ? <span className="od-small">{t("Table.Truncated", { TOP: String(f.tableTop) })}</span> : null}
      </div>
    </div>
  );
}

export function tableSummary(st) {
  const tbl = selectTable(st);
  return { count: tbl.count, total: tbl.total };
}
