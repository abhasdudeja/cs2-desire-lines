// View 1: the ranked OD table (sortable; trips, share, mode split).
import { h, useState } from "./jsx.js";
import { Chip, ModeBar, ModeLegend, ShareBar, Message } from "./widgets.js";
import { selectTable } from "../lib/views.js";
import { fmtInt, fmtPct, cap, modeColor, typeLabel } from "./widgetsFormat.js";
import { toggled, GROUP_DIMS } from "../lib/filters.js";

const DIM_TITLE = { purpose: "Purpose", o_type: "Origin type", d_type: "Destination type", line: "Line", slice: "Time" };
const SLICES = ["00-02", "02-04", "04-06", "06-08", "08-10", "10-12", "12-14", "14-16", "16-18", "18-20", "20-22", "22-24"];

function dimText(dim, v) {
  if (v === "" || v === undefined) return "-";
  if (dim === "o_type" || dim === "d_type") return typeLabel(v);
  if (dim === "slice") return SLICES[Number(v)] || v;
  if (dim === "purpose") return cap(v);
  return v;
}

export default function TableView({ store, st }) {
  const [shown, setShown] = useState(150);
  const f = st.filter;
  const m = st.matrix;
  if (m.error && !m.body) return <Message kind="err" title="The OD data could not be read">{m.error}</Message>;
  if (!m.body) return <Message title="Loading">{m.loading ? "Reading the OD store..." : "Open a filter or press refresh."}</Message>;
  const t = selectTable(st);
  const sort = st.sort.table;
  const head = (col, label, num) => (
    <th className={(num ? "num " : "") + (sort.col === col ? "sorted" : "")} onClick={() => store.setSort("table", col)}>
      {label + (sort.col === col ? (sort.dir === "asc" ? " ▲" : " ▼") : "")}
    </th>
  );
  const unit = f.measure === "trips" ? "Trips" : f.measure === "est" ? "Est. trips" : "Passengers";
  const rows = t.rows.slice(0, shown);
  let maxShare = 0.0001;
  for (const r of t.rows) if (r.share > maxShare) maxShare = r.share;
  return (
    <div>
      <div className="od-row" style={{ margin: "2rem 0 8rem 0" }}>
        <span className="od-lbl">Split rows by</span>
        {GROUP_DIMS.map((g) => (
          <Chip key={g} label={DIM_TITLE[g]} on={f.groupBy.includes(g)} onClick={() => store.setFilter({ groupBy: toggled(f.groupBy, g) })} />
        ))}
        <span className="od-spacer" />
        <ModeLegend modes={t.modes} />
      </div>
      {t.count === 0 ? (
        <Message kind="warn" title="No trips match these filters">
          {m.body.totals && m.body.totals.trips === 0 && (m.body.request.missing_days || []).length
            ? "No data is stored for day " + m.body.request.missing_days.join(", ") + ". "
            : ""}
          Loosen a filter (time of day, a type, a mode) or pick another day. Nothing is recorded until the recorder is switched on in the Recorder tab.
        </Message>
      ) : (
        <table className="od-tbl">
          <thead>
            <tr>
              <th>#</th>
              {head("origin", "Origin")}
              {head("destination", "Destination")}
              {f.groupBy.map((g) => head(g, DIM_TITLE[g]))}
              {head("value", unit, true)}
              {head("share", "Share")}
              <th>Mode split</th>
              {head("dominant", "Main mode")}
            </tr>
          </thead>
          <tbody>
            {rows.map((r, i) => (
              <tr key={r.key}>
                <td className="od-small">{i + 1}</td>
                <td>
                  <span className="od-link" onClick={() => store.setCentre(r.origin, "spider")} title="Show this zone as a spider chart">
                    {r.origin}
                  </span>
                </td>
                <td>
                  <span className="od-link" onClick={() => store.setCentre(r.destination, "spider")} title="Show this zone as a spider chart">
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
                  {cap(r.dominant)}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      <div className="od-row" style={{ marginTop: "8rem" }}>
        {t.rows.length > shown ? (
          <div className="od-btn" onClick={() => setShown(shown + 200)}>
            {"Show " + Math.min(200, t.rows.length - shown) + " more (" + (t.rows.length - shown) + " hidden)"}
          </div>
        ) : null}
        {t.truncated ? <span className="od-small">{"The store held more rows than the " + f.tableTop + " requested: the smallest are left out (raise the row limit, or filter)."}</span> : null}
      </div>
    </div>
  );
}

export function tableSummary(st) {
  const t = selectTable(st);
  return { count: t.count, total: t.total };
}
