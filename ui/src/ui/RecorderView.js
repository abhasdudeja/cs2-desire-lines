// View 5: the recorder's status and on/off switch, the recorded days, and the data source (real recorder or demo city).
import { h, useEffect } from "./jsx.js";
import { Btn, Dropdown, Kpi, Message, ShareBar } from "./widgets.js";
import { fmtInt, fmtNum, fmtMs, fmtBytes, fmtPct, modeLabel, modeColor } from "./widgetsFormat.js";
import { t } from "./i18nUi.js";

const INTERVAL_VALUES = [5, 10, 20, 30, 60, 120];
const intervalOption = (v) => ({ value: v, label: t("Recorder.Interval.Option", { N: String(v) }) });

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
  return (
    <div>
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
        <Kpi label={t("Recorder.Kpi.WorstTick")} value={fmtMs(b.worst_tick_ms || 0)} sub={t("Recorder.Kpi.Budget", { MS: fmtNum(b.budget_ms) })} />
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
        {t("Recorder.Note", { MODES: (b.classes || []).map(modeLabel).join(", ") })}
      </div>

      <div className="od-cols" style={{ marginTop: "10rem" }}>
        <div>
          <div className="od-h3">{t("Recorder.Days.Title")}</div>
          {days.length === 0 ? (
            <div className="od-small">{t("Recorder.Days.None")}</div>
          ) : (
            <table className="od-tbl">
              <thead>
                <tr>
                  <th>{t("Recorder.Days.Col.Day")}</th>
                  <th className="num">{t("Recorder.Days.Col.Trips")}</th>
                  <th>{t("Recorder.Days.Col.Volume")}</th>
                  <th className="num">{t("Recorder.Days.Col.Cycles")}</th>
                  <th className="num">{t("Recorder.Days.Col.Cells")}</th>
                  <th className="num">{t("Recorder.Days.Col.Size")}</th>
                </tr>
              </thead>
              <tbody>
                {[...days].reverse().map((d) => (
                  <tr key={d.day}>
                    <td>{d.closed ? String(d.day) : t("Recorder.Days.Open", { DAY: String(d.day) })}</td>
                    <td className="num">{fmtInt(d.trips)}</td>
                    <td><ShareBar share={d.trips / maxTrips} text="" /></td>
                    <td className="num">{d.cycles}</td>
                    <td className="num">{fmtInt(d.cells)}</td>
                    <td className="num">{d.bytes ? fmtBytes(d.bytes) : "-"}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
        </div>
        <div>
          <div className="od-h3">{t("Recorder.Coverage.Title")}</div>
          {Object.keys(cov).length === 0 ? (
            <div className="od-small">{t("Recorder.Coverage.None")}</div>
          ) : (
            <table className="od-tbl">
              <thead>
                <tr><th>{t("Recorder.Coverage.Col.Mode")}</th><th className="num">{t("Recorder.Days.Col.Trips")}</th><th className="num">{t("Recorder.Coverage.Col.Estimate")}</th><th className="num">{t("Recorder.Coverage.Col.Coverage")}</th></tr>
              </thead>
              <tbody>
                {Object.entries(cov).map(([m, c]) => (
                  <tr key={m}>
                    <td><span className="od-dot" style={{ background: modeColor(m), float: "left", marginTop: "3rem" }} />{modeLabel(m)}</td>
                    <td className="num">{fmtInt(c.trips)}</td>
                    <td className="num">{fmtInt(c.est)}</td>
                    <td className="num">{fmtPct(c.coverage, 0)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
          <div className="od-h3">{t("Recorder.Source.Title")}</div>
          <div className="od-small">
            {(demo ? t("Recorder.Source.Demo") : t("Recorder.Source.Real")) + " " + (b.disk && b.disk.directory ? t("Recorder.Source.Files", { PATH: b.disk.directory }) : "")}
          </div>
          <div style={{ marginTop: "6rem" }}>
            <Btn small onClick={() => store.setDemo(!demo)}>{demo ? t("Recorder.Source.TryRecorded") : t("Recorder.Source.ShowDemo")}</Btn>
          </div>
          {b.last_error ? <div className="od-neg" style={{ marginTop: "6rem" }}>{t("Recorder.LastError", { MESSAGE: String(b.last_error) })}</div> : null}
        </div>
      </div>
    </div>
  );
}
