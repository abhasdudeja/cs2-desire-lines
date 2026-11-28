// View 1: the ranked OD table (sortable; trips, share, mode split).
import { h, useState } from "./jsx.js";
import { Chip, ModeBar, ModeLegend, ShareBar, Message } from "./widgets.js";
import { t } from "./i18nUi.js";
import { selectTable } from "../lib/views.js";
import { fmtInt, fmtPct, modeLabel, purposeLabel, modeColor, typeLabel, SLICE_LABELS } from "./widgetsFormat.js";
import { toggled, GROUP_DIMS } from "../lib/filters.js";
import { Grid, GridHead, GridRow } from "./grid.js";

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
  const unit = t("Unit.Col." + f.measure);
  const rows = tbl.rows.slice(0, shown);
  const cols = [
    { id: "rank", w: 38, label: t("Table.Col.Rank") },
    { id: "origin", grow: 3, label: t("Table.Col.Origin"), sort: "origin" },
    { id: "destination", grow: 3, label: t("Table.Col.Destination"), sort: "destination" },
    ...f.groupBy.map((g) => ({ id: "g_" + g, grow: 2, label: dimTitle(g), sort: g })),
    { id: "value", w: 72, num: true, label: unit, sort: "value" },
    { id: "share", w: 120, label: t("Table.Col.Share"), sort: "share" },
    { id: "modes", w: 108, label: t("Table.Col.ModeSplit") },
    { id: "dominant", w: 112, label: t("Table.Col.MainMode"), sort: "dominant" },
  ];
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
        <Grid>
          <GridHead cols={cols} sort={sort} onSort={(c) => store.setSort("table", c)} />
          {rows.map((r, i) => (
            <GridRow
              key={r.key}
              cols={cols}
              cells={[
                <span className="od-small">{i + 1}</span>,
                <span className="od-link" onClick={() => store.setCentre(r.origin, "spider")} title={t("Table.LinkTip")}>
                  {r.origin}
                </span>,
                <span className="od-link" onClick={() => store.setCentre(r.destination, "spider")} title={t("Table.LinkTip")}>
                  {r.destination}
                </span>,
                ...f.groupBy.map((g) => dimText(g, r.dims[g])),
                fmtInt(r.value),
                <ShareBar share={r.share / maxShare} text={fmtPct(r.share)} />,
                <ModeBar modes={r.modes} />,
                <div className="od-mode">
                  <span className="od-dot" style={{ background: modeColor(r.dominant) }} />
                  <span className="od-grow">{modeLabel(r.dominant)}</span>
                </div>,
              ]}
            />
          ))}
        </Grid>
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
