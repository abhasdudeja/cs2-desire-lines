// "Road flow": the control section of the in-world road-flow overlay (the C# side is src/CS2Od/Flow/, group CS2OdFlow; docs/OD_FLOW.md). It switches the overlay on, chooses
// which trips it counts (the OD panel's current filter, or its own copy), sets the window and the look, and shows the legend (min / median / max and the colour ramp) and the
// cost. The roads themselves are drawn by the game's overlay renderer, not here.
//
// Hook for the OD panel's world tab (WorldView.js exports a `worldSections` array): one marker-block line,
//     // ODFLOW begin
//     import { flowSection } from "./FlowSection.js"; worldSections.push(flowSection);
//     // ODFLOW end
// `flowSection` = { id, title, order, Component }; Component takes { st } (the panel's store state, for its filter and zone list) and optionally { flow } (a flow store, for tests).
import { h, useState, useEffect } from "./jsx.js";
import { Section, Chip, Btn, Seg, Dropdown, MultiDropdown, Check } from "./widgets.js";
import { SliceStrip } from "./FilterPanel.js";
import { injectCss } from "./styles.js";
import { injectFlowCss } from "./flowStyles.js";
import { DEFAULT_MODES, PURPOSE_GROUPS, TYPOLOGIES, modeColor, cap, typeLabel, fmtInt } from "./widgetsFormat.js";
import { toggled } from "../lib/filters.js";
import { createFlowStore } from "../lib/flowStore.js";
import { createFlowGameHost } from "../host/flowHost.js";
import { DECAY_OPTIONS, WINDOW_OPTIONS, WIDTH_OPTIONS, OPACITY_OPTIONS, SCALE_OPTIONS, MIN_OPTIONS, CURVE_OPTIONS, describeQuery, viewStatus, fmtFlow } from "../lib/flowModel.js";

let singleton = null;

/** The one flow store of the game UI, created on first use from window["cs2/api"]. */
export function getFlowStore() {
  if (!singleton) singleton = createFlowStore(createFlowGameHost(window["cs2/api"]));
  return singleton;
}

export function useFlowState(flow) {
  const [s, setS] = useState(flow.getState());
  useEffect(() => {
    const off = flow.subscribe(setS);
    setS(flow.getState());
    return off;
  }, [flow]);
  return s;
}

const typeOptions = TYPOLOGIES.map((t) => ({ value: t, label: typeLabel(t) }));

function measureLabel(m) {
  return m === "est" ? "estimated trips" : m === "pax" ? "passengers" : "trips";
}

function Legend({ v }) {
  const lg = v.legend;
  if (!lg) return null;
  const unit = measureLabel(lg.measure);
  const stops = lg.stops;
  return (
    <div className="fl-legend">
      <div className="od-sec-t"><span>Legend: {unit} per road piece in the window</span></div>
      <div className="fl-bar" style={{ background: lg.gradientCss }} />
      <div className="fl-ticks">
        {stops.map((s, i) => (
          <div key={i} className={"fl-tick" + (i === 0 ? " first" : i === stops.length - 1 ? " last" : "")} style={i === 0 || i === stops.length - 1 ? (i === 0 ? { left: "0%" } : { left: "100%" }) : { left: Math.round(s.t * 100) + "%" }}>
            <i />
            <div>{i === 0 ? "0" : fmtFlow(s.value) + (i === stops.length - 1 ? "+" : "")}</div>
          </div>
        ))}
      </div>
      <div className="fl-nums">
        <span className="fl-num">weakest <b>{fmtFlow(lg.min)}</b></span>
        <span className="fl-num">median <b>{fmtFlow(lg.median)}</b></span>
        <span className="fl-num">strongest <b>{fmtFlow(lg.max)}</b></span>
        <span className="fl-num">colour scale ends at <b>{fmtFlow(lg.scaleMax)}</b> {lg.auto ? "(automatic)" : "(fixed)"}</span>
      </div>
      <div className="od-small" style={{ marginTop: "4rem" }}>
        {lg.empty ? "No road piece yet." : fmtInt(lg.pieces) + " road pieces tracked, " + fmtInt(lg.drawn) + " drawn (the strongest). "}
        Thicker, more opaque and hotter = more {unit}. Window: {v.cyclesText}.
      </div>
    </div>
  );
}

function CostLine({ v }) {
  const c = v.cost;
  if (!c || !v.enabled) return null;
  return (
    <div className="fl-cost">
      Last cycle: {fmtInt(c.offered)} trips offered, {fmtInt(c.matched)} matched, {fmtInt(c.elements)} path elements, hook {c.hookMsLast.toFixed(1)} ms (worst {c.hookMsWorst.toFixed(1)}); build {c.buildMs.toFixed(2)} ms, merge step worst {c.mergeStepMsWorst.toFixed(1)} ms
      {c.truncated ? ", " + c.truncated + " long paths cut" : ""}
      {c.overflow || c.dropped ? ", " + fmtInt(c.overflow) + " overflow / " + fmtInt(c.dropped) + " weak pieces dropped" : ""}
      {c.faults ? ", " + c.faults + " FAULTS" : ""}
    </div>
  );
}

function OwnFilter({ flow, fs, st }) {
  const o = fs.own;
  const zones = st && st.catalog && Array.isArray(st.catalog.zones) ? st.catalog.zones : [];
  const zoneOpts = zones.map((z) => ({ value: z.zone, label: z.zone + (z.kind === "outside" ? " (outside)" : "") }));
  const set = (p) => flow.setOwn(p);
  return (
    <div>
      <div className="od-lbl">Origin</div>
      <MultiDropdown selected={o.oTypes} options={typeOptions} onChange={(x) => set({ oTypes: x })} anyLabel="Any origin type" summaryNoun="types" width={250} />
      {zoneOpts.length ? <MultiDropdown selected={o.origins} options={zoneOpts} onChange={(x) => set({ origins: x })} anyLabel="Any origin zone" summaryNoun="zones" width={250} /> : null}
      <div className="od-lbl" style={{ marginTop: "6rem" }}>Destination</div>
      <MultiDropdown selected={o.dTypes} options={typeOptions} onChange={(x) => set({ dTypes: x })} anyLabel="Any destination type" summaryNoun="types" width={250} />
      {zoneOpts.length ? <MultiDropdown selected={o.dests} options={zoneOpts} onChange={(x) => set({ dests: x })} anyLabel="Any destination zone" summaryNoun="zones" width={250} /> : null}
      <div className="od-lbl" style={{ marginTop: "6rem" }}>Travel mode</div>
      <div className="od-chips">
        {DEFAULT_MODES.map((m) => (
          <Chip key={m} label={cap(m)} color={modeColor(m)} on={o.classes.includes(m)} onClick={() => set({ classes: toggled(o.classes, m) })} />
        ))}
      </div>
      <div className="od-lbl" style={{ marginTop: "4rem" }}>Purpose</div>
      <div className="od-chips">
        {PURPOSE_GROUPS.map((p) => (
          <Chip key={p} label={cap(p)} on={o.purposes.includes(p)} onClick={() => set({ purposes: toggled(o.purposes, p) })} />
        ))}
      </div>
      <div className="od-lbl" style={{ marginTop: "4rem" }}>Time of day (2 h slices)</div>
      <SliceStrip from={o.sliceFrom} to={o.sliceTo} onChange={(a, b) => set({ sliceFrom: a, sliceTo: b })} />
      <div className="od-row" style={{ marginTop: "6rem" }}>
        <span className="od-lbl">Count</span>
        <Seg value={o.measure} onChange={(x) => set({ measure: x })} options={[{ value: "trips", label: "Trips" }, { value: "est", label: "Estimate", title: "expanded to all trips" }, { value: "pax", label: "Passengers" }]} />
      </div>
    </div>
  );
}

export function FlowSection({ st, flow: injected }) {
  const flow = injected || getFlowStore();
  injectCss();
  injectFlowCss();
  const fs = useFlowState(flow);
  const v = viewStatus(fs.status);
  const s = v.settings;
  const panelFilter = st && st.filter ? st.filter : null;
  useEffect(() => {
    flow.onMounted();
  }, [flow]);
  useEffect(() => {
    if (panelFilter) flow.followPanel(panelFilter);
  }, [flow, panelFilter]);

  const patch = (p) => flow.patchSettings(p);
  const decayOpts = DECAY_OPTIONS;
  const winOpts = WINDOW_OPTIONS.map((n) => ({ value: n, label: n + (n === 1 ? " cycle" : " cycles") }));
  const widthOpts = WIDTH_OPTIONS.map((n) => ({ value: n, label: n + " m" }));
  const opOpts = OPACITY_OPTIONS.map((n) => ({ value: n, label: Math.round(n * 100) + " %" }));
  const scaleOpts = [{ value: 0, label: "Automatic (the strongest)" }, ...SCALE_OPTIONS.map((n) => ({ value: n, label: "Fixed at " + n }))];
  const minOpts = MIN_OPTIONS.map((n) => ({ value: n, label: n === 0 ? "show all" : "hide below " + n }));
  const curveOpts = CURVE_OPTIONS.map((n) => ({ value: n, label: n + " roads" }));
  const decayValue = decayOpts.some((d) => d.value === s.decay) ? s.decay : 1;
  const followText = fs.panelQuery ? describeQuery(fs.panelQuery) : v.filterText;

  return (
    <div className="fl-root">
      <div className="fl-head">
        <span className="fl-title">Road flow on the map</span>
        <span className={"fl-badge " + v.tone}>{v.label}</span>
        <span className="od-spacer" />
        <Btn primary={!s.enabled} onClick={() => flow.setEnabled(!s.enabled)} title="Draw the roads that carry the chosen trips, coloured and thickened by how many use them">
          {s.enabled ? "Switch the overlay off" : "Show road flow on the map"}
        </Btn>
      </div>
      <div className={"od-msg" + (v.tone === "err" ? " err" : v.tone === "warn" ? " warn" : "")} style={{ margin: "4rem 0 6rem 0", padding: "8rem 12rem" }}>
        {v.message}
        {v.canEnableRecorder ? (
          <div className="od-row" style={{ marginTop: "6rem" }}>
            <Btn primary onClick={() => flow.enableRecorder()} title="Switch the OD recorder on and ask for a cycle now">Switch the OD recorder on</Btn>
          </div>
        ) : null}
        {v.filterError ? <div className="fl-err">Filter: {v.filterError}</div> : null}
        {v.lastError ? <div className="fl-err">{v.lastError}</div> : null}
      </div>

      <div className="fl-cols">
        <div className="fl-col">
          <Section title="Which trips">
            <Seg
              value={fs.mode}
              onChange={(m) => flow.setMode(m)}
              options={[{ value: "follow", label: "Follow the OD panel", title: "use the filters of the OD table, spider and radar" }, { value: "own", label: "Own filter", title: "choose the trips here" }]}
            />
            {fs.mode === "follow" ? (
              <div className="fl-follow">Counting: <b>{followText}</b>
                <div className="od-small" style={{ marginTop: "3rem" }}>Change the origin / destination types, zones, mode, purpose and time in the filters on the left; the overlay follows after a moment. The day is ignored: the overlay is live.</div>
              </div>
            ) : (
              <OwnFilter flow={flow} fs={fs} st={st} />
            )}
          </Section>
          <Section title="Window">
            <div className="od-row">
              <span className="od-lbl">Last</span>
              <Dropdown value={s.window} options={winOpts} onChange={(n) => patch({ window: n })} width={120} />
              <span className="od-lbl">Fade older</span>
              <Dropdown value={decayValue} options={decayOpts} onChange={(n) => patch({ decay: n })} width={160} />
            </div>
            <div className="od-note">A cycle is one pass over all movers (every recorder interval, 20 game minutes by default). A trip is counted once per window. Time slices outside the chosen hours do not age the window.</div>
          </Section>
        </div>

        <div className="fl-col">
          <Section title="Look">
            <div className="od-row">
              <span className="od-lbl">Width</span>
              <Dropdown value={s.width_m} options={widthOpts} onChange={(n) => patch({ width_m: n })} width={120} />
              <span className="od-lbl">Opacity</span>
              <Dropdown value={s.opacity} options={opOpts} onChange={(n) => patch({ opacity: n })} width={120} />
            </div>
            <div className="od-row">
              <span className="od-lbl">Colour scale</span>
              <Dropdown value={s.scale_max} options={scaleOpts} onChange={(n) => patch({ scale_max: n })} width={190} />
            </div>
            <div className="od-row">
              <span className="od-lbl">Steps</span>
              <Seg value={s.scale_mode} onChange={(m) => patch({ scale_mode: m })} options={[{ value: "sqrt", label: "Square root", title: "keeps light flows visible" }, { value: "linear", label: "Linear" }]} />
            </div>
            <div className="od-row">
              <span className="od-lbl">Hide</span>
              <Dropdown value={s.min_value} options={minOpts} onChange={(n) => patch({ min_value: n })} width={140} />
              <span className="od-lbl">Draw at most</span>
              <Dropdown value={s.max_curves} options={curveOpts} onChange={(n) => patch({ max_curves: n })} width={130} />
            </div>
          </Section>
          <Section title="Counting details">
            <Check on={s.junctions} label="Include the lanes inside junctions" onChange={(on) => patch({ junctions: on })} />
            <Check on={s.riders} label="Follow riders along their transit line's road" onChange={(on) => patch({ riders: on })} />
            <Check on={s.projected} label="Paint onto the road surface (projected style)" onChange={(on) => patch({ projected: on })} />
          </Section>
          <div className="od-row" style={{ marginTop: "8rem" }}>
            <Btn onClick={() => flow.runNow()} title="Ask the recorder for a cycle right now">Read the movers now</Btn>
            <Btn onClick={() => flow.clear()} title="Forget the cycles counted so far">Clear the window</Btn>
          </div>
        </div>
      </div>

      <Legend v={v} />
      <CostLine v={v} />
    </div>
  );
}

/** The descriptor the world tab lists. */
export const flowSection = { id: "flow", title: "Road flow", order: 50, Component: FlowSection };

export default FlowSection;
