// View 5: the recorder's status and on/off switch, the recorded days, and the data source (real recorder or demo city).
import { h, useEffect } from "./jsx.js";
import { Btn, Dropdown, Kpi, Message, ShareBar } from "./widgets.js";
import { fmtInt, fmtNum, fmtMs, fmtBytes, fmtPct, cap, modeColor } from "./widgetsFormat.js";

const INTERVALS = [5, 10, 20, 30, 60, 120].map((v) => ({ value: v, label: "every " + v + " game min" }));

export default function RecorderView({ store, st }) {
  useEffect(() => {
    const t = setInterval(() => store.refresh(), 3000);
    return () => clearInterval(t);
  }, []);
  const s = st.status;
  const rec = st.recorder;
  const days = st.days.body && Array.isArray(st.days.body.days) ? st.days.body.days : [];
  if (s.error && !s.body) return <Message kind="err" title="The recorder status could not be read">{s.error}</Message>;
  if (!s.body) return <Message title="Loading">Reading the recorder status...</Message>;
  const b = s.body;
  const today = b.today || {};
  const cov = today.coverage || {};
  const demo = st.source === "synthetic";
  const maxTrips = Math.max(1, ...days.map((d) => d.trips));
  const set = (req) => store.setRecorder(req);
  return (
    <div>
      {demo ? (
        <Message kind="warn" title="Demo data">
          The numbers in this panel come from a built-in demo city, not from your game: the advanced "Demo data" option is on (Options, Mods, OD Analyzer). The recorder switch below changes the demo store only.
          <div style={{ marginTop: "8rem" }}>
            <Btn small onClick={() => store.setDemo(false)}>Use recorded data when available</Btn>
          </div>
        </Message>
      ) : null}
      <div className="od-kpis" style={{ marginTop: "8rem" }}>
        <Kpi label="Recorder" value={b.enabled ? "ON" : "OFF"} cls={b.enabled ? "od-pos" : ""} sub={b.idle_reason || ""} />
        <Kpi label="Trips today" value={fmtInt(today.trips || 0)} sub={today.est ? "est. " + fmtInt(today.est) : "game day " + (b.game_day || "-")} />
        <Kpi label="Cycles run" value={fmtInt(b.cycles_run || 0)} sub={b.cycle_in_progress ? "one in progress" : "every " + b.interval_game_minutes + " game min"} />
        <Kpi label="Worst tick" value={fmtMs(b.worst_tick_ms || 0)} sub={"budget " + fmtNum(b.budget_ms) + " ms"} />
        <Kpi label="Days on disk" value={fmtInt(b.disk ? b.disk.days : days.length)} sub={"keeps " + b.keep_days} />
      </div>
      <div className="od-row" style={{ marginTop: "4rem" }}>
        <Btn primary={!b.enabled} onClick={() => set({ enabled: !b.enabled })} disabled={rec.loading}>
          {b.enabled ? "Switch recording OFF" : "Switch recording ON"}
        </Btn>
        <Dropdown value={b.interval_game_minutes} options={INTERVALS.some((o) => o.value === b.interval_game_minutes) ? INTERVALS : [{ value: b.interval_game_minutes, label: "every " + b.interval_game_minutes + " game min" }, ...INTERVALS]} onChange={(v) => set({ interval_game_minutes: v })} width={170} />
        <Btn onClick={() => set({ run_now: true })} disabled={!b.enabled} title="Start a cycle at the next tick">Record a cycle now</Btn>
        <Btn onClick={() => set({ flush: true })} title="Write today's counts to disk now">Save now</Btn>
        {rec.error ? <span className="od-neg" style={{ marginLeft: "8rem" }}>{rec.error}</span> : null}
        {rec.body && rec.body.error ? <span className="od-neg" style={{ marginLeft: "8rem" }}>{rec.body.error}</span> : null}
      </div>
      <div className="od-note">
        {"Recording is ON by default and spends at most " + fmtNum(b.budget_ms) + " ms per tick (worst tick above). Interval, budget, days kept and the recorded modes are also in Options, Mods, OD Analyzer; both places show the same saved settings. Recorded modes: " + (b.classes || []).join(", ") + "."}
      </div>

      <div className="od-cols" style={{ marginTop: "10rem" }}>
        <div>
          <div className="od-h3">Recorded days</div>
          {days.length === 0 ? (
            <div className="od-small">No day recorded yet. Switch recording on and let a game day pass.</div>
          ) : (
            <table className="od-tbl">
              <thead>
                <tr>
                  <th>Day</th>
                  <th className="num">Trips</th>
                  <th>Volume</th>
                  <th className="num">Cycles</th>
                  <th className="num">Cells</th>
                  <th className="num">Size</th>
                </tr>
              </thead>
              <tbody>
                {[...days].reverse().map((d) => (
                  <tr key={d.day}>
                    <td>{d.day + (d.closed ? "" : " (open)")}</td>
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
          <div className="od-h3">Coverage of today's trips</div>
          {Object.keys(cov).length === 0 ? (
            <div className="od-small">Coverage appears once a cycle has run today. Coverage = trips counted / estimate of all trips; short walks are under-counted unless the interval is short.</div>
          ) : (
            <table className="od-tbl">
              <thead>
                <tr><th>Mode</th><th className="num">Trips</th><th className="num">Estimate</th><th className="num">Coverage</th></tr>
              </thead>
              <tbody>
                {Object.entries(cov).map(([m, c]) => (
                  <tr key={m}>
                    <td><span className="od-dot" style={{ background: modeColor(m), float: "left", marginTop: "3rem" }} />{cap(m)}</td>
                    <td className="num">{fmtInt(c.trips)}</td>
                    <td className="num">{fmtInt(c.est)}</td>
                    <td className="num">{fmtPct(c.coverage, 0)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
          <div className="od-h3">Data source</div>
          <div className="od-small">
            {demo ? "Demo city (synthetic)." : "Recorded trips of this save."} {b.disk && b.disk.directory ? "Files: " + b.disk.directory : ""}
          </div>
          {demo ? (
            <div style={{ marginTop: "6rem" }}>
              <Btn small onClick={() => store.setDemo(false)}>Try recorded data</Btn>
            </div>
          ) : null}
          {b.last_error ? <div className="od-neg" style={{ marginTop: "6rem" }}>{"Recorder error: " + b.last_error}</div> : null}
        </div>
      </div>
    </div>
  );
}
