// The panel: toolbar button, frame, tabs, summary line, the active view and the export bar.
import { h, Fragment, useState, useEffect } from "./jsx.js";
import { Btn, Sep, SwapIcon, CrossIcon } from "./widgets.js";
import FilterPanel from "./FilterPanel.js";
import { ScrollArea } from "./ScrollArea.js";
import TableView from "./TableView.js";
import SpiderView from "./SpiderView.js";
import GridView from "./GridView.js";
import RadarView from "./RadarView.js";
import CompareView from "./CompareView.js";
import RecorderView from "./RecorderView.js";
import FirstRunBanner from "./FirstRunBanner.js";
import EmptyState, { emptyReason } from "./EmptyState.js";
// WORLD begin: the World tab (in-world overlays)
import WorldView, { WORLD_TAB } from "./WorldView.js";
// WORLD end
import { injectCss } from "./styles.js";
import { selectTable, selectCompare, selectGrid, buildExport } from "../lib/views.js";
import { describe, daySpecLabel } from "../lib/filters.js";
import { fmtInt, fmtMs, fmtBytes } from "./widgetsFormat.js";
import { t, tRich, useGameLocalization } from "./i18nUi.js";

export function useStoreState(store) {
  const [st, setSt] = useState(store.getState());
  useEffect(() => {
    const off = store.subscribe(setSt);
    setSt(store.getState());
    return off;
  }, [store]);
  return st;
}

// the tab text is the catalogue entry "Tab.<id>"
const TABS = [
  { id: "table" },
  { id: "spider" },
  { id: "grid" },
  { id: "radar" },
  { id: "compare" },
  { id: "recorder" },
  WORLD_TAB, // WORLD
];

function Summary({ st }) {
  const f = st.filter;
  const view = f.view;
  const parts = [];
  let ms = null;
  let busy = false;
  if (view === "table") {
    const tbl = selectTable(st);
    parts.push(<div key="a">{tRich("Summary.Table", { PAIRS: <b>{fmtInt(tbl.count)}</b>, TOTAL: <b>{fmtInt(tbl.total)}</b>, UNIT: t("Unit.Lower." + f.measure) })}</div>);
    ms = st.matrix.ms;
    busy = st.matrix.loading;
  } else if (view === "spider" || view === "radar") {
    const b = st.spider.body;
    if (b && b.found !== false && b.centre) parts.push(<div key="a">{tRich("Summary.Spider", { ZONE: <b>{b.zone}</b>, OUT: <b>{fmtInt(b.centre.total_out)}</b>, IN: <b>{fmtInt(b.centre.total_in)}</b>, CITY: fmtInt(b.city_total) })}</div>);
    ms = st.spider.ms;
    busy = st.spider.loading;
  } else if (view === "grid") {
    if (st.matrix.body && st.matrix.purpose === "grid") {
      const g = selectGrid(st, {});
      parts.push(<div key="a">{tRich("Summary.Grid", { ZONES: <b>{fmtInt(g.cells.length)}</b>, TOTAL: <b>{fmtInt(g.total)}</b>, UNIT: t("Unit.Lower." + f.measure) })}</div>);
    }
    ms = st.matrix.ms;
    busy = st.matrix.loading;
  } else if (view === "compare") {
    const c = selectCompare(st);
    if (c) parts.push(<div key="a">{tRich("Summary.Compare", { A: daySpecLabel(f.cmpA), B: daySpecLabel(f.cmpB), TOTALA: <b>{fmtInt(c.totalA)}</b>, TOTALB: <b>{fmtInt(c.totalB)}</b> })}</div>);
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
      {parts.length && filt.length ? <Sep /> : null}
      {filt.map((x, i) => (
        <Fragment key={i}>
          {i > 0 ? <Sep /> : null}
          <div className="od-sumpart">{x}</div>
        </Fragment>
      ))}
      <span className="od-spacer" />
      {busy ? <span className="od-spin">{t("Summary.Reading")}</span> : ms !== null && ms !== undefined ? <span className="od-small">{fmtMs(ms)}</span> : null}
    </div>
  );
}

function ExportBar({ store, st }) {
  const view = st.filter.view;
  const ex = buildExport(view, st);
  const last = st.lastExport;
  return (
    <div className="od-foot">
      <Btn primary disabled={!ex} onClick={() => ex && store.exportFile("csv", ex.stem, ex.csv)} title={t("Export.CsvTip")}>
        {t("Export.Csv")}
      </Btn>
      <Btn disabled={!ex} onClick={() => ex && store.exportFile("json", ex.stem, ex.json)} title={t("Export.JsonTip")}>
        {t("Export.Json")}
      </Btn>
      <Btn onClick={() => store.refresh()} title={t("Export.RefreshTip")}>{t("Export.Refresh")}</Btn>
      <span className="od-small" style={{ marginLeft: "6rem", flex: "1 1 0", minWidth: 0 }}>
        {!last ? (ex ? t("Export.Ready", { COUNT: ex.rows }) : t("Export.Nothing"))
          : last.pending ? t("Export.Writing")
          : last.ok ? <span>{tRich("Export.Saved", { PATH: <span className="od-mono">{last.path}</span>, SIZE: fmtBytes(last.bytes) })}</span>
          : <span className="od-neg">{t("Export.Failed", { ERROR: String(last.error) })}</span>}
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
      <span style={{ fontSize: "16rem", fontWeight: 600 }}>{t("Header.Title")}</span>
      {demo ? <span className="od-badge demo" title={t("Header.Badge.DemoTip")}>{t("Header.Badge.Demo")}</span> : <span className="od-badge real">{t("Header.Badge.Recorded")}</span>}
      {city ? <span className="od-badge city" title={t("Header.Badge.CityTip")}>{city.branches > 1 ? t("Header.Badge.CityTimeline", { NAME: city.name, BRANCH: String(city.branch), COUNT: String(city.branches) }) : city.name}</span> : null}
      {rec !== null ? <span className={"od-badge rec" + (rec ? " on" : "")}>{rec ? t("Header.Badge.Recording") : t("Header.Badge.RecorderOff")}</span> : null}
    </div>
  );
}

function Body({ store, st }) {
  const view = st.filter.view;
  const empty = view !== "recorder" && view !== "world" ? emptyReason(st) : null; // nothing recorded yet: a message instead of empty tables
  return (
    <div className="od-root">
      <FirstRunBanner store={store} />
      <div className="od-body">
        <FilterPanel store={store} st={st} />
        <div className="od-main">
          <div className="od-tabs">
            {TABS.map((tab) => (
              <div key={tab.id} className={"od-tab" + (view === tab.id ? " on" : "")} onClick={() => store.setView(tab.id)}>
                {t("Tab." + tab.id)}
              </div>
            ))}
          </div>
          <Summary st={st} />
          <ScrollArea className="od-content" innerClassName="od-content-in">
            {empty ? <EmptyState reason={empty} store={store} /> : null}
            {!empty && view === "table" ? <TableView store={store} st={st} /> : null}
            {!empty && view === "spider" ? <SpiderView store={store} st={st} /> : null}
            {!empty && view === "grid" ? <GridView store={store} st={st} /> : null}
            {!empty && view === "radar" ? <RadarView store={store} st={st} /> : null}
            {!empty && view === "compare" ? <CompareView store={store} st={st} /> : null}
            {view === "recorder" ? <RecorderView store={store} st={st} /> : null}
            {view === "world" ? <WorldView store={store} st={st} /> : null /* WORLD */}
          </ScrollArea>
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
      <ui.Panel draggable onClose={close} className="od-panel" initialPosition={{ x: 0.06, y: 0.12 }} header={<Header st={st} />}>
        {children}
      </ui.Panel>
    );
  }
  return (
    <div style={{ position: "fixed", left: "50%", top: "3%", transform: "translateX(-50%)", zIndex: 30, background: "rgba(42,55,83,0.97)", border: "1rem solid rgba(255,255,255,.2)", borderRadius: "8rem", boxShadow: "0 8rem 40rem rgba(0,0,0,.6)" }} className="od-panel od-root">
      <div style={{ display: "flex", flexDirection: "row", alignItems: "center", padding: "9rem 12rem", background: "rgba(60,78,115,.95)", borderRadius: "8rem 8rem 0 0" }}>
        <div style={{ flex: "1 1 auto" }}><Header st={st} /></div>
        <div className="od-btn sm" onClick={close} style={{ marginRight: 0 }}><CrossIcon /></div>
      </div>
      {children}
    </div>
  );
}

// The toolbar button shows one of the game's own icons (no image file ships). "Pathways" is used by an installed mod, so the path exists; it is not the map pin two other mods
// already put in the same toolbar, which made the button hard to find (2026-11-28).
const TOOLBAR_ICON = "Media/Game/Icons/Pathways.svg";

/** The component the game mounts at "GameTopLeft": the toolbar button and, while open, the panel. */
export function createRoot(store, ui) {
  return function OdRoot() {
    injectCss();
    useGameLocalization();
    const st = useStoreState(store);
    useEffect(() => {
      if (store.getState().open) store.onOpened();
    }, []);
    const open = st.open;
    const Button = ui && ui.Button;
    const Tooltip = ui && ui.Tooltip;
    const toggle = () => store.setOpen(!open);
    const btn = Button ? (
      <Button src={TOOLBAR_ICON} selected={open} variant="floating" onSelect={toggle} />
    ) : (
      <div className={"od-btn" + (open ? " pri" : "")} onClick={toggle} style={{ position: "fixed", left: "8rem", top: "8rem", zIndex: 20, marginRight: 0 }}>{t("Toolbar.ButtonText")}</div>
    );
    return (
      <div>
        {Tooltip ? <Tooltip tooltip={t("Toolbar.Tooltip")}>{btn}</Tooltip> : btn}
        {open ? <Frame ui={ui} store={store} st={st}><Body store={store} st={st} /></Frame> : null}
      </div>
    );
  };
}
