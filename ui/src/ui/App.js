// The panel: toolbar button, frame, tabs, summary line, the active view and the export bar.
import { h, useState, useEffect } from "./jsx.js";
import { Btn } from "./widgets.js";
import FilterPanel from "./FilterPanel.js";
import TableView from "./TableView.js";
import SpiderView from "./SpiderView.js";
import RadarView from "./RadarView.js";
import CompareView from "./CompareView.js";
import RecorderView from "./RecorderView.js";
// WORLD begin: the World tab (in-world overlays)
import WorldView, { WORLD_TAB } from "./WorldView.js";
// WORLD end
import { injectCss } from "./styles.js";
import { selectTable, selectCompare, buildExport } from "../lib/views.js";
import { describe, daySpecLabel } from "../lib/filters.js";
import { fmtInt, fmtMs, fmtBytes } from "./widgetsFormat.js";

export function useStoreState(store) {
  const [st, setSt] = useState(store.getState());
  useEffect(() => {
    const off = store.subscribe(setSt);
    setSt(store.getState());
    return off;
  }, [store]);
  return st;
}

const TABS = [
  { id: "table", label: "OD table" },
  { id: "spider", label: "Spider map" },
  { id: "radar", label: "Radar" },
  { id: "compare", label: "Compare days" },
  { id: "recorder", label: "Recorder and data" },
  WORLD_TAB, // WORLD
];

function Summary({ st }) {
  const f = st.filter;
  const view = f.view;
  const parts = [];
  let ms = null;
  let busy = false;
  if (view === "table") {
    const t = selectTable(st);
    parts.push(<span key="a"><b>{fmtInt(t.count)}</b> pairs, <b>{fmtInt(t.total)}</b> {f.measure === "trips" ? "trips" : f.measure}</span>);
    ms = st.matrix.ms;
    busy = st.matrix.loading;
  } else if (view === "spider" || view === "radar") {
    const b = st.spider.body;
    if (b && b.found !== false && b.centre) parts.push(<span key="a"><b>{b.zone}</b>: out <b>{fmtInt(b.centre.total_out)}</b>, in <b>{fmtInt(b.centre.total_in)}</b>, city total {fmtInt(b.city_total)}</span>);
    ms = st.spider.ms;
    busy = st.spider.loading;
  } else if (view === "compare") {
    const c = selectCompare(st);
    if (c) parts.push(<span key="a">{daySpecLabel(f.cmpA)} vs {daySpecLabel(f.cmpB)}: <b>{fmtInt(c.totalA)}</b> to <b>{fmtInt(c.totalB)}</b></span>);
    ms = st.compare.ms;
    busy = st.compare.loading;
  } else {
    ms = st.status.ms;
    busy = st.status.loading;
  }
  const filt = view === "recorder" ? [] : describe(f);
  return (
    <div className="od-summary">
      {parts}
      {parts.length ? <span style={{ margin: "0 8rem" }}>{"·"}</span> : null}
      <span>{filt.join(" · ")}</span>
      <span className="od-spacer" />
      {busy ? <span className="od-spin">reading...</span> : ms !== null && ms !== undefined ? <span className="od-small">{fmtMs(ms)}</span> : null}
    </div>
  );
}

function ExportBar({ store, st }) {
  const view = st.filter.view;
  const ex = buildExport(view, st);
  const last = st.lastExport;
  return (
    <div className="od-foot">
      <Btn primary disabled={!ex} onClick={() => ex && store.exportFile("csv", ex.stem, ex.csv)} title="Write the current view as a CSV file under the mod data folder">
        Export CSV
      </Btn>
      <Btn disabled={!ex} onClick={() => ex && store.exportFile("json", ex.stem, ex.json)} title="Write the current view and its filters as a JSON file">
        Export JSON
      </Btn>
      <Btn onClick={() => store.refresh()} title="Read the view again">Refresh</Btn>
      <span className="od-small" style={{ marginLeft: "6rem", flex: "1 1 0", minWidth: 0 }}>
        {!last ? (ex ? ex.rows + " rows ready to export. Files go to ModsData/CS2Od/od_exports." : "Nothing to export for this view yet.")
          : last.pending ? "Writing..."
          : last.ok ? <span>Saved <span className="od-mono">{last.path}</span> ({fmtBytes(last.bytes)})</span>
          : <span className="od-neg">{"Export failed: " + last.error}</span>}
      </span>
    </div>
  );
}

/** The city the panel shows: from the recorder status when it is loaded, else from the days answer (null while neither is known). */
export function currentCity(st) {
  const sc = st.status && st.status.body && st.status.body.city;
  const dc = st.days && st.days.body && st.days.body.city;
  const c = sc && sc.name ? sc : dc && dc.name ? dc : null;
  if (!c) return null;
  const branch = st.days && st.days.body && st.days.body.branch ? st.days.body.branch : sc && sc.view_branch ? sc.view_branch : 1;
  const count = st.days && st.days.body && Array.isArray(st.days.body.branches) ? st.days.body.branches.length : 1;
  return { name: c.name, branch, branches: count };
}

function Header({ st }) {
  const demo = st.source === "synthetic";
  const rec = st.status.body ? st.status.body.enabled : null;
  const city = currentCity(st);
  return (
    <div className="od-root" style={{ display: "flex", flexDirection: "row", alignItems: "center", width: "100%" }}>
      <span style={{ fontSize: "16rem", fontWeight: 600 }}>Origin - Destination</span>
      {demo ? <span className="od-badge demo" title="The numbers come from a built-in demo city">DEMO DATA</span> : <span className="od-badge real">RECORDED</span>}
      {city ? <span className="od-badge city" title="The city whose recorded days this panel shows">{city.name + (city.branches > 1 ? " · timeline " + city.branch + "/" + city.branches : "")}</span> : null}
      {rec !== null ? <span className={"od-badge rec" + (rec ? " on" : "")}>{rec ? "RECORDING" : "RECORDER OFF"}</span> : null}
    </div>
  );
}

function Body({ store, st }) {
  const view = st.filter.view;
  return (
    <div className="od-root">
      <div className="od-body">
        <FilterPanel store={store} st={st} />
        <div className="od-main">
          <div className="od-tabs">
            {TABS.map((t) => (
              <div key={t.id} className={"od-tab" + (view === t.id ? " on" : "")} onClick={() => store.setView(t.id)}>
                {t.label}
              </div>
            ))}
          </div>
          <Summary st={st} />
          <div className="od-content">
            {view === "table" ? <TableView store={store} st={st} /> : null}
            {view === "spider" ? <SpiderView store={store} st={st} /> : null}
            {view === "radar" ? <RadarView store={store} st={st} /> : null}
            {view === "compare" ? <CompareView store={store} st={st} /> : null}
            {view === "recorder" ? <RecorderView store={store} st={st} /> : null}
            {view === "world" ? <WorldView store={store} st={st} /> : null /* WORLD */}
          </div>
          <ExportBar store={store} st={st} />
        </div>
      </div>
    </div>
  );
}

/** Frame of the window: the game's draggable Panel when the UI library has one, else a plain centred box (the browser preview). */
function Frame({ ui, store, st, children }) {
  const close = () => store.setOpen(false);
  if (ui && ui.Panel) {
    return (
      <ui.Panel draggable onClose={close} className="od-panel" initialPosition={{ x: 0.06, y: 0.07 }} header={<Header st={st} />}>
        {children}
      </ui.Panel>
    );
  }
  return (
    <div style={{ position: "fixed", left: "50%", top: "3%", transform: "translateX(-50%)", zIndex: 30, background: "rgba(42,55,83,0.97)", border: "1rem solid rgba(255,255,255,.2)", borderRadius: "8rem", boxShadow: "0 8rem 40rem rgba(0,0,0,.6)" }} className="od-panel od-root">
      <div style={{ display: "flex", flexDirection: "row", alignItems: "center", padding: "9rem 12rem", background: "rgba(60,78,115,.95)", borderRadius: "8rem 8rem 0 0" }}>
        <div style={{ flex: "1 1 auto" }}><Header st={st} /></div>
        <div className="od-btn sm" onClick={close} style={{ marginRight: 0 }}>{"✕"}</div>
      </div>
      {children}
    </div>
  );
}

/** The component the game mounts at "GameTopLeft": the toolbar button and, while open, the panel. */
export function createRoot(store, ui) {
  return function OdRoot() {
    injectCss();
    const st = useStoreState(store);
    useEffect(() => {
      if (store.getState().open) store.onOpened();
    }, []);
    const open = st.open;
    const Button = ui && ui.Button;
    const Tooltip = ui && ui.Tooltip;
    const toggle = () => store.setOpen(!open);
    const btn = Button ? (
      <Button src="Media/Game/Icons/MapMarker.svg" selected={open} variant="floating" onSelect={toggle} />
    ) : (
      <div className={"od-btn" + (open ? " pri" : "")} onClick={toggle} style={{ position: "fixed", left: "8rem", top: "8rem", zIndex: 20, marginRight: 0 }}>OD</div>
    );
    return (
      <div>
        {Tooltip ? <Tooltip tooltip="Origin-destination analysis (OD panel)">{btn}</Tooltip> : btn}
        {open ? <Frame ui={ui} store={store} st={st}><Body store={store} st={st} /></Frame> : null}
      </div>
    );
  };
}
