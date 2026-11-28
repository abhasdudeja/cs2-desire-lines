// View 5: the recorder's status and on/off switch, the recorded days, and the data source (real recorder or demo city).
import { h, useEffect, useState } from "./jsx.js";
import { Btn, Dropdown, Kpi, Message, ShareBar } from "./widgets.js";
import { fmtInt, fmtNum, fmtMs, fmtBytes, fmtPct, cap, modeColor } from "./widgetsFormat.js";
import { cityRows, deleteRequest, capOptions } from "../lib/cities.js";

const INTERVALS = [5, 10, 20, 30, 60, 120].map((v) => ({ value: v, label: "every " + v + " game min" }));

// The Cities section: every city with recorded data, the current one first; deleting needs a second click (a confirm step in the row).
function Cities({ store, st }) {
  const [confirm, setConfirm] = useState(null); // a city key, or "all": the delete awaiting its confirmation
  const c = st.cities;
  const rows = cityRows(c.body);
  const total = c.body && c.body.total_bytes ? c.body.total_bytes : 0;
  const doDelete = (key) => {
    setConfirm(null);
    store.setRecorder(deleteRequest(key));
  };
  if (c.error && !c.body) return <div className="od-neg">{"The city list could not be read: " + c.error}</div>;
  if (!c.body) return <div className="od-small">Reading the cities...</div>;
  const nameOf = (key) => {
    const r = rows.find((x) => x.key === key);
    return r ? r.name : key;
  };
  return (
    <div>
      {rows.length === 0 ? (
        <div className="od-small">No city has recorded data yet.</div>
      ) : (
        <table className="od-tbl">
          <thead>
            <tr><th>City</th><th className="num">Days</th><th className="num">Size</th><th>Last played</th><th></th></tr>
          </thead>
          <tbody>
            {rows.map((r) => (
              <tr key={r.key}>
                <td title={"folder " + r.key}>
                  {r.name}
                  {r.current ? <span className="od-badge real" style={{ display: "inline-block", marginLeft: "6rem" }}>CURRENT</span> : null}
                  {r.legacy ? <span className="od-small">{" (from before cities were separated)"}</span> : null}
                  {r.branches > 1 ? <span className="od-small">{" · " + r.branches + " timelines"}</span> : null}
                </td>
                <td className="num">{r.days + (r.days ? " (" + r.first_day + "-" + r.last_day + ")" : "")}</td>
                <td className="num">{fmtBytes(r.bytes)}</td>
                <td>{r.lastPlayed}</td>
                <td>
                  {confirm === r.key ? (
                    <span>
                      <Btn small primary onClick={() => doDelete(r.key)} title="Deletes this city's recorded days for good">Yes, delete</Btn>
                      <Btn small onClick={() => setConfirm(null)}>Cancel</Btn>
                    </span>
                  ) : (
                    <Btn small onClick={() => setConfirm(r.key)} title="Delete the recorded data of this city (the city itself is not touched)">Delete data</Btn>
                  )}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      {confirm && confirm !== "all" ? <div className="od-small od-neg" style={{ marginTop: "4rem" }}>{"Delete all recorded days of " + nameOf(confirm) + "? This cannot be undone."}</div> : null}
      <div className="od-row" style={{ marginTop: "6rem" }}>
        <span className="od-small" style={{ marginRight: "8rem" }}>{"Total on disk: " + fmtBytes(total) + ". Cap:"}</span>
        <Dropdown value={c.body.disk_cap_mb} options={capOptions(c.body.disk_cap_mb)} onChange={(v) => store.setRecorder({ max_disk_mb: v })} width={110} up />
        {rows.length > 0 ? (
          confirm === "all" ? (
            <span>
              <Btn small primary onClick={() => doDelete("all")} title="Deletes every city's recorded days for good">Yes, delete everything</Btn>
              <Btn small onClick={() => setConfirm(null)}>Cancel</Btn>
            </span>
          ) : (
            <Btn small onClick={() => setConfirm("all")} title="Delete the recorded data of every city">Delete all data</Btn>
          )
        ) : null}
      </div>
      {confirm === "all" ? <div className="od-small od-neg" style={{ marginTop: "4rem" }}>Delete the recorded data of ALL cities? This cannot be undone.</div> : null}
      <div className="od-small" style={{ marginTop: "4rem" }}>
        {"When the disk cap is exceeded the oldest days of the least recently played city go first. The recorder keeps the newest " + (st.status.body ? st.status.body.keep_days : "14") + " game days of each city."}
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
  if (s.error && !s.body) return <Message kind="err" title="The recorder status could not be read">{s.error}</Message>;
  if (!s.body) return <Message title="Loading">Reading the recorder status...</Message>;
  const b = s.body;
  const today = b.today || {};
  const cov = today.coverage || {};
  const demo = st.source === "synthetic";
  const maxTrips = Math.max(1, ...days.map((d) => d.trips));
  const set = (req) => store.setRecorder(req);
  const city = b.city || (st.days.body && st.days.body.city) || null;
  const branches = st.days.body && Array.isArray(st.days.body.branches) ? st.days.body.branches : [];
  return (
    <div>
      {city && city.branch_notice ? <Message kind="warn" title="An older save was loaded">{city.branch_notice}</Message> : null}
      {demo ? (
        <Message kind="warn" title="Demo data">
          The numbers in this panel come from a built-in demo city, not from your game. Either the OD recorder is not running, or demo data is forced in the mod options. The recorder switch below changes the demo store only.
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
        {"Recording is OFF by default and costs a few ms per cycle while it runs (worst tick above). The choice is saved with the mod's settings. Recorded modes: " + (b.classes || []).join(", ") + "."}
      </div>

      <div className="od-cols" style={{ marginTop: "10rem" }}>
        <div>
          <div className="od-h3">{city && city.name ? "Recorded days of " + city.name : "Recorded days"}</div>
          {branches.length > 1 ? (
            <div className="od-small" style={{ marginBottom: "4rem" }}>
              {"Timelines: " + branches.map((x) => (x.viewed ? "[" : "") + x.id + (x.viewed ? "]" : "") + " (days " + x.first_day + "-" + x.last_day + (x.active ? ", recording" : "") + ")").join(", ") + ". An older save of this city was loaded after later days were recorded, so each timeline keeps its own days."}
            </div>
          ) : null}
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
                    <td>{d.day + (d.closed ? "" : " (open)") + (d.branch > 1 ? " · timeline " + d.branch : "")}</td>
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
            {demo ? "Demo city (synthetic)." : "Recorded trips of " + (city && city.name ? city.name : "this save") + "."} {b.disk && b.disk.directory ? "Files: " + b.disk.directory : ""}
          </div>
          <div style={{ marginTop: "6rem" }}>
            <Btn small onClick={() => store.setDemo(!demo)}>{demo ? "Try recorded data" : "Show demo data"}</Btn>
          </div>
          {b.last_error ? <div className="od-neg" style={{ marginTop: "6rem" }}>{"Recorder error: " + b.last_error}</div> : null}
        </div>
      </div>
      <div className="od-h3" style={{ marginTop: "10rem" }}>Cities</div>
      <Cities store={store} st={st} />
    </div>
  );
}
