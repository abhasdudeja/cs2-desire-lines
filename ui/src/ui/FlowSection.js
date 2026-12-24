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
import { SliceStrip, measureOptions } from "./FilterPanel.js";
import { t, tRich } from "./i18nUi.js";
import { localizeDecimal } from "../lib/i18n.js";
import { injectCss } from "./styles.js";
import { injectFlowCss } from "./flowStyles.js";
import { DEFAULT_MODES, PURPOSE_GROUPS, TYPOLOGIES, modeColor, modeLabel, purposeLabel, typeLabel, fmtInt } from "./widgetsFormat.js";
import { toggled } from "../lib/filters.js";
import { createFlowStore } from "../lib/flowStore.js";
import { createFlowGameHost } from "../host/flowHost.js";
import { DECAY_OPTIONS, WINDOW_OPTIONS, WIDTH_OPTIONS, OPACITY_OPTIONS, SCALE_OPTIONS, MIN_OPTIONS, CURVE_OPTIONS, describeQuery, viewStatus, fmtFlow, flowUnit } from "../lib/flowModel.js";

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

const d1 = (x) => localizeDecimal(Number(x).toFixed(1));
const d2 = (x) => localizeDecimal(Number(x).toFixed(2));

function Legend({ v }) {
  const lg = v.legend;
  if (!lg) return null;
  const unit = flowUnit(lg.measure);
  const stops = lg.stops;
  return (
    <div className="fl-legend">
      <div className="od-sec-t"><span>{t("Flow.Legend.Title", { UNIT: unit })}</span></div>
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
        <span className="fl-num">{tRich("Flow.Legend.Weakest", { VALUE: <b>{fmtFlow(lg.min)}</b> })}</span>
        <span className="fl-num">{tRich("Flow.Legend.Median", { VALUE: <b>{fmtFlow(lg.median)}</b> })}</span>
        <span className="fl-num">{tRich("Flow.Legend.Strongest", { VALUE: <b>{fmtFlow(lg.max)}</b> })}</span>
        <span className="fl-num">{tRich("Flow.Legend.ScaleEnds", { VALUE: <b>{fmtFlow(lg.scaleMax)}</b>, MODE: lg.auto ? t("Flow.Legend.Automatic") : t("Flow.Legend.Fixed") })}</span>
      </div>
      <div className="od-small" style={{ marginTop: "4rem" }}>
        {(lg.empty ? t("Flow.Legend.Empty") : t("Flow.Legend.Pieces", { PIECES: fmtInt(lg.pieces), DRAWN: fmtInt(lg.drawn) })) + " " + t("Flow.Legend.Help", { UNIT: unit, WINDOW: v.cyclesText })}
      </div>
    </div>
  );
}

function CostLine({ v }) {
  const c = v.cost;
  if (!c || !v.enabled) return null;
  return (
    <div className="fl-cost">
      {t("Flow.Cost.Main", { OFFERED: fmtInt(c.offered), MATCHED: fmtInt(c.matched), ELEMENTS: fmtInt(c.elements), HOOK: d1(c.hookMsLast), HOOKWORST: d1(c.hookMsWorst), BUILD: d2(c.buildMs), MERGE: d1(c.mergeStepMsWorst) })}
      {c.truncated ? t("Flow.Cost.Cut", { N: String(c.truncated) }) : ""}
      {c.overflow || c.dropped ? t("Flow.Cost.Dropped", { OVERFLOW: fmtInt(c.overflow), DROPPED: fmtInt(c.dropped) }) : ""}
      {c.faults ? t("Flow.Cost.Faults", { N: String(c.faults) }) : ""}
    </div>
  );
}

function OwnFilter({ flow, fs, st }) {
  const o = fs.own;
  const zones = st && st.catalog && Array.isArray(st.catalog.zones) ? st.catalog.zones : [];
  const typeOptions = TYPOLOGIES.map((ty) => ({ value: ty, label: typeLabel(ty) }));
  const zoneOpts = zones.map((z) => ({ value: z.zone, label: z.kind === "outside" ? t("Zone.OutsideOption", { ZONE: z.zone }) : z.zone }));
  const set = (p) => flow.setOwn(p);
  return (
    <div>
      {zoneOpts.length ? <div className="od-lbl">{t("Filter.Any.Title")}</div> : null}
      {zoneOpts.length ? <MultiDropdown selected={o.anyZones} options={zoneOpts} onChange={(x) => set({ anyZones: x })} anyLabel={t("Filter.Any.AnyZone")} summaryKey="Widget.Zones" width={250} /> : null}
      <div className="od-lbl" style={{ marginTop: "6rem" }}>{t("Filter.Origin.Title")}</div>
      <MultiDropdown selected={o.oTypes} options={typeOptions} onChange={(x) => set({ oTypes: x })} anyLabel={t("Filter.Origin.AnyType")} summaryKey="Widget.Types" width={250} />
      {zoneOpts.length ? <MultiDropdown selected={o.origins} options={zoneOpts} onChange={(x) => set({ origins: x })} anyLabel={t("Filter.Origin.AnyZone")} summaryKey="Widget.Zones" width={250} /> : null}
      <div className="od-lbl" style={{ marginTop: "6rem" }}>{t("Filter.Dest.Title")}</div>
      <MultiDropdown selected={o.dTypes} options={typeOptions} onChange={(x) => set({ dTypes: x })} anyLabel={t("Filter.Dest.AnyType")} summaryKey="Widget.Types" width={250} />
      {zoneOpts.length ? <MultiDropdown selected={o.dests} options={zoneOpts} onChange={(x) => set({ dests: x })} anyLabel={t("Filter.Dest.AnyZone")} summaryKey="Widget.Zones" width={250} /> : null}
      <div className="od-lbl" style={{ marginTop: "6rem" }}>{t("Filter.Mode.Title")}</div>
      <div className="od-chips">
        {DEFAULT_MODES.map((m) => (
          <Chip key={m} label={modeLabel(m)} color={modeColor(m)} on={o.classes.includes(m)} onClick={() => set({ classes: toggled(o.classes, m) })} />
        ))}
      </div>
      <div className="od-lbl" style={{ marginTop: "4rem" }}>{t("Filter.Purpose.Title")}</div>
      <div className="od-chips">
        {PURPOSE_GROUPS.map((p) => (
          <Chip key={p} label={purposeLabel(p)} on={o.purposes.includes(p)} onClick={() => set({ purposes: toggled(o.purposes, p) })} />
        ))}
      </div>
      <div className="od-lbl" style={{ marginTop: "4rem" }}>{t("Filter.Time.Title")}</div>
      <SliceStrip from={o.sliceFrom} to={o.sliceTo} onChange={(a, b) => set({ sliceFrom: a, sliceTo: b })} />
      <div className="od-row" style={{ marginTop: "6rem" }}>
        <span className="od-lbl">{t("Filter.Count.Label")}</span>
        <Seg value={o.measure} onChange={(x) => set({ measure: x })} options={measureOptions()} />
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
  const decayOpts = DECAY_OPTIONS.map((o) => ({ value: o.value, label: t(o.labelKey) }));
  const winOpts = WINDOW_OPTIONS.map((n) => ({ value: n, label: t("Flow.Window.Cycles", { COUNT: n }) }));
  const widthOpts = WIDTH_OPTIONS.map((n) => ({ value: n, label: t("Format.M", { VALUE: String(n) }) }));
  const opOpts = OPACITY_OPTIONS.map((n) => ({ value: n, label: t("Flow.Opacity.Option", { VALUE: String(Math.round(n * 100)) }) }));
  const scaleOpts = [{ value: 0, label: t("Flow.Scale.Auto") }, ...SCALE_OPTIONS.map((n) => ({ value: n, label: t("Flow.Scale.Fixed", { N: String(n) }) }))];
  const minOpts = MIN_OPTIONS.map((n) => ({ value: n, label: n === 0 ? t("Flow.Hide.None") : t("Flow.Hide.Below", { N: String(n) }) }));
  const curveOpts = CURVE_OPTIONS.map((n) => ({ value: n, label: t("Flow.Curves.Option", { N: String(n) }) }));
  const decayValue = decayOpts.some((d) => d.value === s.decay) ? s.decay : 1;
  const followText = fs.panelQuery ? describeQuery(fs.panelQuery) : v.filterText;

  return (
    <div className="fl-root">
      <div className="fl-head">
        <span className="fl-title">{t("Flow.Title")}</span>
        <span className={"fl-badge " + v.tone}>{v.label}</span>
        <span className="od-spacer" />
        <Btn primary={!s.enabled} onClick={() => flow.setEnabled(!s.enabled)} title={t("Flow.SwitchTip")}>
          {s.enabled ? t("Flow.Switch.Off") : t("Flow.Switch.On")}
        </Btn>
      </div>
      <div className={"od-msg" + (v.tone === "err" ? " err" : v.tone === "warn" ? " warn" : "")} style={{ margin: "4rem 0 6rem 0", padding: "8rem 12rem" }}>
        {v.message}
        {v.canEnableRecorder ? (
          <div className="od-row" style={{ marginTop: "6rem" }}>
            <Btn primary onClick={() => flow.enableRecorder()} title={t("Flow.EnableRecorderTip")}>{t("Flow.EnableRecorder")}</Btn>
          </div>
        ) : null}
        {v.filterError ? <div className="fl-err">{t("Flow.FilterError", { MESSAGE: v.filterError })}</div> : null}
        {v.lastError ? <div className="fl-err">{v.lastError}</div> : null}
      </div>

      <div className="fl-cols">
        <div className="fl-col">
          <Section title={t("Flow.Which.Title")}>
            <Seg
              value={fs.mode}
              onChange={(m) => flow.setMode(m)}
              options={[{ value: "follow", label: t("Flow.Which.Follow"), title: t("Flow.Which.FollowTip") }, { value: "own", label: t("Flow.Which.Own"), title: t("Flow.Which.OwnTip") }]}
            />
            {fs.mode === "follow" ? (
              <div className="fl-follow">{tRich("Flow.Which.Counting", { WHAT: <b>{followText}</b> })}
                <div className="od-small" style={{ marginTop: "3rem" }}>{t("Flow.Which.FollowNote")}</div>
              </div>
            ) : (
              <OwnFilter flow={flow} fs={fs} st={st} />
            )}
          </Section>
          <Section title={t("Flow.Window.Title")}>
            <div className="od-row">
              <span className="od-lbl">{t("Flow.Window.Last")}</span>
              <Dropdown value={s.window} options={winOpts} onChange={(n) => patch({ window: n })} width={120} />
              <span className="od-lbl">{t("Flow.Window.Fade")}</span>
              <Dropdown value={decayValue} options={decayOpts} onChange={(n) => patch({ decay: n })} width={160} />
            </div>
            <div className="od-note">{t("Flow.Window.Note")}</div>
          </Section>
        </div>

        <div className="fl-col">
          <Section title={t("Flow.Look.Title")}>
            <div className="od-row">
              <span className="od-lbl">{t("Flow.Look.Width")}</span>
              <Dropdown value={s.width_m} options={widthOpts} onChange={(n) => patch({ width_m: n })} width={120} />
              <span className="od-lbl">{t("Flow.Look.Opacity")}</span>
              <Dropdown value={s.opacity} options={opOpts} onChange={(n) => patch({ opacity: n })} width={120} />
            </div>
            <div className="od-row">
              <span className="od-lbl">{t("Flow.Look.Scale")}</span>
              <Dropdown value={s.scale_max} options={scaleOpts} onChange={(n) => patch({ scale_max: n })} width={190} />
            </div>
            <div className="od-row">
              <span className="od-lbl">{t("Flow.Look.Steps")}</span>
              <Seg value={s.scale_mode} onChange={(m) => patch({ scale_mode: m })} options={[{ value: "sqrt", label: t("Flow.Look.Sqrt"), title: t("Flow.Look.SqrtTip") }, { value: "linear", label: t("Flow.Look.Linear") }]} />
            </div>
            <div className="od-row">
              <span className="od-lbl">{t("Flow.Look.Hide")}</span>
              <Dropdown value={s.min_value} options={minOpts} onChange={(n) => patch({ min_value: n })} width={140} />
              <span className="od-lbl">{t("Flow.Look.DrawAtMost")}</span>
              <Dropdown value={s.max_curves} options={curveOpts} onChange={(n) => patch({ max_curves: n })} width={130} />
            </div>
          </Section>
          <Section title={t("Flow.Details.Title")}>
            <Check on={s.junctions} label={t("Flow.Details.Junctions")} onChange={(on) => patch({ junctions: on })} />
            <Check on={s.riders} label={t("Flow.Details.Riders")} onChange={(on) => patch({ riders: on })} />
            <Check on={s.projected} label={t("Flow.Details.Projected")} onChange={(on) => patch({ projected: on })} />
          </Section>
          <div className="od-row" style={{ marginTop: "8rem" }}>
            <Btn onClick={() => flow.runNow()} title={t("Flow.RunNowTip")}>{t("Flow.RunNow")}</Btn>
            <Btn onClick={() => flow.clear()} title={t("Flow.ClearTip")}>{t("Flow.Clear")}</Btn>
          </div>
        </div>
      </div>

      <Legend v={v} />
      <CostLine v={v} />
    </div>
  );
}

/** The descriptor the world tab lists. */
export const flowSection = { id: "flow", get title() { return t("Flow.SectionTitle"); }, order: 50, Component: FlowSection };

export default FlowSection;
