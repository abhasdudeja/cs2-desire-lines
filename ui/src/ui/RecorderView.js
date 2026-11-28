// View 5: the recorder's status and on/off switch, the recorded days, and the data source (real recorder or demo city).
import { h, Fragment, useEffect, useState } from "./jsx.js";
import { Grid, GridHead, GridRow } from "./grid.js";
import { Btn, Dropdown, Kpi, Message, ShareBar } from "./widgets.js";
import { fmtInt, fmtNum, fmtMs, fmtBytes, fmtPct, modeLabel, modeColor } from "./widgetsFormat.js";
import { t } from "./i18nUi.js";
import { cityRows, deleteRequest, capOptions } from "../lib/cities.js";

const INTERVAL_VALUES = [5, 10, 20, 30, 60, 120];
const intervalOption = (v) => ({ value: v, label: t("Recorder.Interval.Option", { N: String(v) }) });

// "[2] (days 40-52, recording)": the viewed timeline is in brackets.
const timelineLabel = (x) => t(x.active ? "Recorder.Timelines.ItemActive" : "Recorder.Timelines.Item", { ID: x.viewed ? "[" + x.id + "]" : String(x.id), FIRST: String(x.first_day), LAST: String(x.last_day) });

// columns of the Cities list (ui/grid.js): the city cell and the action cell hold several inline parts, so they are flex cells
const cityCols = () => [
  { id: "city", grow: 3, fx: true, label: t("Cities.Col.City") },
  { id: "days", w: 110, num: true, label: t("Cities.Col.Days") },
  { id: "size", w: 76, num: true, label: t("Cities.Col.Size") },
  { id: "last", w: 120, label: t("Cities.Col.LastPlayed") },
  { id: "act", w: 190, fx: true, label: "" },
];

// The Cities section: every city with recorded data, the current one first; deleting needs a second click (a confirm step in the row).
// The folder of the recorded days, from "ModsData" on (the full path is long and would be clipped): backslashes become slashes without a regex.
function shortDataPath(dir) {
  const p = String(dir).split("\\").join("/");
  const i = p.indexOf("ModsData/");
  return i >= 0 ? p.slice(i) : p;
}

function Cities({ store, st }) {
  const [confirm, setConfirm] = useState(null); // a city key, or "all": the delete awaiting its confirmation
  const c = st.cities;
  const cols = cityCols();
  const rows = cityRows(c.body);
  const total = c.body && c.body.total_bytes ? c.body.total_bytes : 0;
  const doDelete = (key) => {
    setConfirm(null);
    store.setRecorder(deleteRequest(key));
  };
  if (c.error && !c.body) return <div className="od-neg">{t("Cities.Error", { MESSAGE: String(c.error) })}</div>;
  if (!c.body) return <div className="od-small">{t("Cities.Loading")}</div>;
  const nameOf = (key) => {
    const r = rows.find((x) => x.key === key);
    return r ? r.name : key;
  };
  return (
    <div>
      {rows.length === 0 ? (
        <div className="od-small">{t("Cities.None")}</div>
      ) : (
        <Grid>
          <GridHead cols={cols} />
          {rows.map((r) => (
            <GridRow
              key={r.key}
              cols={cols}
              title={t("Cities.Row.Tip", { KEY: r.key })}
              cells={[
                <>
                  <span className="od-grow">{r.name}</span>
                  {r.current ? <span className="od-badge real">{t("Cities.Current")}</span> : null}
                  {r.legacy ? <span className="od-small od-ml">{t("Cities.Legacy.Note")}</span> : null}
                  {r.branches > 1 ? <span className="od-small od-ml">{t("Cities.Timelines", { COUNT: r.branches })}</span> : null}
                </>,
                r.days ? t("Cities.DaysRange", { DAYS: String(r.days), FIRST: String(r.first_day), LAST: String(r.last_day) }) : String(r.days),
                fmtBytes(r.bytes),
                r.lastPlayed,
                confirm === r.key ? (
                  <>
                    <Btn small primary onClick={() => doDelete(r.key)} title={t("Cities.Delete.YesTip")}>{t("Cities.Delete.Yes")}</Btn>
                    <Btn small onClick={() => setConfirm(null)}>{t("Cities.Cancel")}</Btn>
                  </>
                ) : (
                  <Btn small onClick={() => setConfirm(r.key)} title={t("Cities.Delete.Tip")}>{t("Cities.Delete")}</Btn>
                ),
              ]}
            />
          ))}
        </Grid>
      )}
      {confirm && confirm !== "all" ? <div className="od-small od-neg" style={{ marginTop: "4rem" }}>{t("Cities.Confirm.One", { NAME: nameOf(confirm) })}</div> : null}
      <div className="od-row" style={{ marginTop: "6rem" }}>
        <span className="od-small" style={{ marginRight: "8rem" }}>{t("Cities.Total", { SIZE: fmtBytes(total) })}</span>
        <Dropdown value={c.body.disk_cap_mb} options={capOptions(c.body.disk_cap_mb)} onChange={(v) => store.setRecorder({ max_disk_mb: v })} width={110} up />
        {rows.length > 0 ? (
          confirm === "all" ? (
            <span>
              <Btn small primary onClick={() => doDelete("all")} title={t("Cities.DeleteAll.YesTip")}>{t("Cities.DeleteAll.Yes")}</Btn>
              <Btn small onClick={() => setConfirm(null)}>{t("Cities.Cancel")}</Btn>
            </span>
          ) : (
            <Btn small onClick={() => setConfirm("all")} title={t("Cities.DeleteAll.Tip")}>{t("Cities.DeleteAll")}</Btn>
          )
        ) : null}
      </div>
      {confirm === "all" ? <div className="od-small od-neg" style={{ marginTop: "4rem" }}>{t("Cities.Confirm.All")}</div> : null}
      <div className="od-small" style={{ marginTop: "4rem" }}>
        {t("Cities.Footer", { N: String(st.status.body ? st.status.body.keep_days : 14) })}
      </div>
    </div>
  );
}

export default function RecorderView({ store, st }) {
  useEffect(() => {
    const t = setInterval(() => store.refresh(), 3000);
    return () => clearInterval(t);
  }, []);
  const s = st.status;
  const rec = st.recorder;
  const days = st.days.body && Array.isArray(st.days.body.days) ? st.days.body.days : [];
  if (s.error && !s.body) return <Message kind="err" title={t("Recorder.Err.Title")}>{s.error}</Message>;
  if (!s.body) return <Message title={t("Common.Loading")}>{t("Recorder.Loading.Text")}</Message>;
  const b = s.body;
  const today = b.today || {};
  const cov = today.coverage || {};
  const demo = st.source === "synthetic";
  const maxTrips = Math.max(1, ...days.map((d) => d.trips));
  const set = (req) => store.setRecorder(req);
  const INTERVALS = INTERVAL_VALUES.map(intervalOption);
  const dayCols = [
    { id: "day", grow: 1, label: t("Recorder.Days.Col.Day") },
    { id: "trips", w: 58, num: true, label: t("Recorder.Days.Col.Trips") },
    { id: "volume", w: 76, label: t("Recorder.Days.Col.Volume") },
    { id: "cycles", w: 52, num: true, label: t("Recorder.Days.Col.Cycles") },
    { id: "cells", w: 56, num: true, label: t("Recorder.Days.Col.Cells") },
    { id: "size", w: 66, num: true, label: t("Recorder.Days.Col.Size") },
  ];
  const covCols = [
    { id: "mode", grow: 1, label: t("Recorder.Coverage.Col.Mode") },
    { id: "trips", w: 58, num: true, label: t("Recorder.Days.Col.Trips") },
    { id: "est", w: 66, num: true, label: t("Recorder.Coverage.Col.Estimate") },
    { id: "cov", w: 74, num: true, label: t("Recorder.Coverage.Col.Coverage") },
  ];
  const city = b.city || (st.days.body && st.days.body.city) || null;
  const branches = st.days.body && Array.isArray(st.days.body.branches) ? st.days.body.branches : [];
  return (
    <div>
      {city && city.branch_notice ? <Message kind="warn" title={t("Recorder.Branch.Title")}>{city.branch_notice}</Message> : null}
      {demo ? (
        <Message kind="warn" title={t("Recorder.Demo.Title")}>
          {t("Recorder.Demo.Text")}
          <div style={{ marginTop: "8rem" }}>
            <Btn small onClick={() => store.setDemo(false)}>{t("Recorder.Demo.UseRecorded")}</Btn>
          </div>
        </Message>
      ) : null}
      <div className="od-kpis" style={{ marginTop: "8rem" }}>
        <Kpi label={t("Recorder.Kpi.Recorder")} value={b.enabled ? t("Recorder.Kpi.On") : t("Recorder.Kpi.Off")} cls={b.enabled ? "od-pos" : ""} sub={b.idle_reason || ""} />
        <Kpi label={t("Recorder.Kpi.TripsToday")} value={fmtInt(today.trips || 0)} sub={today.est ? t("Recorder.Kpi.Est", { N: fmtInt(today.est) }) : t("Recorder.Kpi.GameDay", { DAY: String(b.game_day || "-") })} />
        <Kpi label={t("Recorder.Kpi.Cycles")} value={fmtInt(b.cycles_run || 0)} sub={b.cycle_in_progress ? t("Recorder.Kpi.InProgress") : t("Recorder.Kpi.Every", { N: String(b.interval_game_minutes) })} />
        <Kpi label={t("Recorder.Kpi.WorstTick")} value={fmtMs(b.last_cycle && b.last_cycle.max_tick_ms != null ? b.last_cycle.max_tick_ms : b.worst_tick_ms || 0)} sub={t("Recorder.Kpi.BudgetSince", { MS: fmtNum(b.budget_ms), WORST: fmtMs(b.worst_tick_ms || 0) })} />
        <Kpi label={t("Recorder.Kpi.DaysOnDisk")} value={fmtInt(b.disk ? b.disk.days : days.length)} sub={t("Recorder.Kpi.Keeps", { N: String(b.keep_days) })} />
      </div>
      <div className="od-row" style={{ marginTop: "4rem" }}>
        <Btn primary={!b.enabled} onClick={() => set({ enabled: !b.enabled })} disabled={rec.loading}>
          {b.enabled ? t("Recorder.Switch.Off") : t("Recorder.Switch.On")}
        </Btn>
        <Dropdown value={b.interval_game_minutes} options={INTERVALS.some((o) => o.value === b.interval_game_minutes) ? INTERVALS : [intervalOption(b.interval_game_minutes), ...INTERVALS]} onChange={(v) => set({ interval_game_minutes: v })} width={170} />
        <Btn onClick={() => set({ run_now: true })} disabled={!b.enabled} title={t("Recorder.RunNowTip")}>{t("Recorder.RunNow")}</Btn>
        <Btn onClick={() => set({ flush: true })} title={t("Recorder.SaveNowTip")}>{t("Recorder.SaveNow")}</Btn>
        {rec.error ? <span className="od-neg" style={{ marginLeft: "8rem" }}>{rec.error}</span> : null}
        {rec.body && rec.body.error ? <span className="od-neg" style={{ marginLeft: "8rem" }}>{rec.body.error}</span> : null}
      </div>
      <div className="od-note">
        {t("Recorder.Note", { BUDGET: fmtNum(b.budget_ms), MODES: (b.classes || []).map(modeLabel).join(", ") })}
      </div>

      <div className="od-cols" style={{ marginTop: "10rem" }}>
        <div style={{ flex: "3 1 0" }}>
          <div className="od-h3">{city && city.name ? t("Recorder.Days.Of", { CITY: city.name }) : t("Recorder.Days.Title")}</div>
          {branches.length > 1 ? (
            <div className="od-small" style={{ marginBottom: "4rem" }}>
              {t("Recorder.Timelines", { LIST: branches.map(timelineLabel).join(", ") })}
            </div>
          ) : null}
          {days.length === 0 ? (
            <div className="od-small">{t("Recorder.Days.None")}</div>
          ) : (
            <Grid>
              <GridHead cols={dayCols} />
              {[...days].reverse().map((d) => (
                <GridRow
                  key={d.day}
                  cols={dayCols}
                  cells={[
                    (d.closed ? String(d.day) : t("Recorder.Days.Open", { DAY: String(d.day) })) + (d.branch > 1 ? t("Recorder.Days.Timeline", { BRANCH: String(d.branch) }) : ""),
                    fmtInt(d.trips),
                    <ShareBar share={d.trips / maxTrips} text="" />,
                    String(d.cycles),
                    fmtInt(d.cells),
                    d.bytes ? fmtBytes(d.bytes) : "-",
                  ]}
                />
              ))}
            </Grid>
          )}
        </div>
        <div style={{ flex: "2 1 0" }}>
          <div className="od-h3">{t("Recorder.Coverage.Title")}</div>
          {Object.keys(cov).length === 0 ? (
            <div className="od-small">{t("Recorder.Coverage.None")}</div>
          ) : (
            <Grid>
              <GridHead cols={covCols} />
              {Object.entries(cov).map(([m, c]) => (
                <GridRow
                  key={m}
                  cols={covCols}
                  cells={[
                    <div className="od-mode">
                      <span className="od-dot" style={{ background: modeColor(m) }} />
                      <span className="od-grow">{modeLabel(m)}</span>
                    </div>,
                    fmtInt(c.trips),
                    fmtInt(c.est),
                    fmtPct(c.coverage, 0),
                  ]}
                />
              ))}
            </Grid>
          )}
          <div className="od-h3">{t("Recorder.Source.Title")}</div>
          <div className="od-small">{demo ? t("Recorder.Source.Demo") : city && city.name ? t("Recorder.Source.RealCity", { CITY: city.name }) : t("Recorder.Source.Real")}</div>
          {b.disk && b.disk.directory ? <div className="od-small od-path">{t("Recorder.Source.Files", { PATH: shortDataPath(b.disk.directory) })}</div> : null}
          {b.last_error ? <div className="od-neg" style={{ marginTop: "6rem" }}>{t("Recorder.LastError", { MESSAGE: String(b.last_error) })}</div> : null}
        </div>
      </div>
      <div className="od-h3" style={{ marginTop: "10rem" }}>{t("Cities.Title")}</div>
      <Cities store={store} st={st} />
    </div>
  );
}
