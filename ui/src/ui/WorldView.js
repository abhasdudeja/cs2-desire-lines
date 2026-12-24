// The "World" tab: switches for drawing the panel's current OD view as desire lines in the 3D city (docs/OD_WORLD.md). The tab is a stack of SECTIONS: `worldSections` is a plain
// array of components, rendered in order with the same props ({ store, st, world, ws }); other features that belong to the in-world overlays (the road-flow section, ...) push their
// own component onto it from their module. ArcsSection below is this feature's section and has no dependency on the others.
import { h, useState, useEffect } from "./jsx.js";
import { ZoneStepper, Section, Btn, Seg, Dropdown, Check } from "./widgets.js";
import { modeColor, MODES, modeLabel, fmtInt } from "./widgetsFormat.js";
import { WIDTH_STEPS, OPACITY_STEPS, PARTNER_STEPS, MAX_ARCS, MODES as ARC_MODES, DRAPES, describeStatus, legendText, nearestStep } from "../lib/world.js";
import { DIRECTIONS } from "../lib/filters.js";
import { t } from "./i18nUi.js";

/** The tab entry (App.js lists it with the others). */
export const WORLD_TAB = { id: "world" };

export function useWorldState(world) {
  const [ws, setWs] = useState(world ? world.getState() : null);
  useEffect(() => {
    if (!world) return undefined;
    const off = world.subscribe(setWs);
    setWs(world.getState());
    return off;
  }, [world]);
  return ws;
}

function Lbl({ children }) {
  return <div className="od-lbl" style={{ marginTop: "7rem", marginBottom: "3rem" }}>{children}</div>;
}

function Steps({ steps, value, onPick, suffix = "%" }) {
  const cur = nearestStep(steps, value);
  return (
    <div className="od-chips">
      {steps.map((s) => (
        <div key={s} className={"od-chip" + (s === cur ? " on" : "")} onClick={() => onPick(s)}>
          {suffix === "%" ? t("Format.Pct", { VALUE: String(s) }) : s + suffix}
        </div>
      ))}
    </div>
  );
}

function StatusLine({ ws }) {
  const d = describeStatus(ws.status, ws.enabled);
  const color = d.tone === "ok" ? "#7ed36b" : d.tone === "bad" ? "#ff6b5e" : d.tone === "warn" ? "#ffb347" : "#9aa4b2";
  return (
    <div className="od-row" style={{ alignItems: "flex-start", marginBottom: "6rem" }}>
      <span className="od-dot" style={{ background: color, marginTop: "4rem" }} />
      <div style={{ flex: "1 1 0", minWidth: 0 }}>
        <b>{d.title}</b>
        {d.detail ? <div className="od-small">{d.detail}</div> : null}
      </div>
    </div>
  );
}

function Legend({ ws, direction }) {
  const modes = MODES.slice(0, 5);
  return (
    <div>
      <div className="od-chips" style={{ marginTop: "2rem" }}>
        {modes.map((m) => (
          <div key={m} className="od-chip" style={{ cursor: "default" }}>
            <span className="od-dot" style={{ background: modeColor(m) }} />
            <span>{modeLabel(m)}</span>
          </div>
        ))}
      </div>
      <div className="od-note">{legendText(ws.mode, direction) + " " + t("World.Legend.Details")}</div>
    </div>
  );
}

/** Switch, mode, centre zone and look of the zone-to-zone arcs. */
export function ArcsSection({ store, st, world, ws }) {
  const f = st.filter;
  const zones = (st.catalog && st.catalog.zones) || [];
  const zoneOptions = [...zones]
    .sort((a, b) => b.out + b.in - (a.out + a.in))
    .map((z) => ({ value: z.zone, label: z.zone + "  (" + fmtInt(z.out + z.in) + ")" }));
  const centreKnown = f.centre && zoneOptions.some((o) => o.value === f.centre);
  const demo = st.source === "synthetic";
  return (
    <Section title={t("World.Arcs.Title")} right={<span className="od-small">{ws.enabled ? t("World.Arcs.On") : t("World.Arcs.Off")}</span>}>
      <div className="od-row" style={{ marginBottom: "6rem" }}>
        <Btn primary={!ws.enabled} onClick={() => world.setEnabled(!ws.enabled)} title={t("World.Arcs.SwitchTip")}>
          {ws.enabled ? t("World.Arcs.Hide") : t("World.Arcs.Show")}
        </Btn>
        {ws.status && ws.status.state === "disabled" ? (
          <Btn small onClick={() => world.resetGuard()} title={t("World.Arcs.ResetTip")}>
            {t("World.Arcs.Reset")}
          </Btn>
        ) : null}
      </div>
      {demo ? <div className="od-note" style={{ color: "#ffb347" }}>{t("World.Arcs.DemoNote")}</div> : null}
      <StatusLine ws={ws} />

      <Lbl>{t("World.WhatToDraw")}</Lbl>
      <Seg options={ARC_MODES.map((o) => ({ value: o.value, label: t(o.labelKey), title: t(o.titleKey) }))} value={ws.mode} onChange={(v) => world.setMode(v)} />
      {ws.mode === "centre" ? (
        <div>
          <Lbl>{t("Spider.Centre.Label")}</Lbl>
          <div className="od-row">
            <Dropdown value={centreKnown ? f.centre : null} options={zoneOptions} onChange={(z) => store.setCentre(z)} width={230} placeholder={t("World.Centre.Placeholder")} />
            <ZoneStepper zones={zones} value={f.centre} onChange={(z) => store.setCentre(z)} />
          </div>
          <Lbl>{t("Filter.Direction.Label")}</Lbl>
          <Seg
            options={DIRECTIONS.map((d) => ({ value: d, label: d === "out" ? t("Direction.Out") : d === "in" ? t("Direction.In") : t("Direction.Both") }))}
            value={f.direction}
            onChange={(d) => store.setFilter({ direction: d })}
          />
          <Lbl>{t("World.Partners")}</Lbl>
          <Steps steps={PARTNER_STEPS} value={f.topN} suffix="" onPick={(n) => store.setFilter({ topN: n })} />
        </div>
      ) : (
        <div className="od-note">{t("World.PairsNote", { MAX: String(MAX_ARCS) })}</div>
      )}

      <Lbl>{t("World.LineWidth")}</Lbl>
      <Steps steps={WIDTH_STEPS} value={ws.widthPct} onPick={(v) => world.setWidthPct(v)} />
      <Lbl>{t("World.Opacity")}</Lbl>
      <Steps steps={OPACITY_STEPS} value={ws.opacityPct} onPick={(v) => world.setOpacityPct(v)} />
      <Lbl>{t("World.DrawingStyle")}</Lbl>
      <Seg options={DRAPES.map((o) => ({ value: o.value, label: t(o.labelKey), title: t(o.titleKey) }))} value={ws.drape} onChange={(v) => world.setDrape(v)} />
      <Check on={ws.markers} label={t("World.Markers")} onChange={(v) => world.setMarkers(v)} />
      <Legend ws={ws} direction={f.direction} />
    </Section>
  );
}

/** Sections of the World tab, rendered in order. Push more section components here (they receive { store, st, world, ws }). */
export const worldSections = [ArcsSection];
// ODFLOW begin: the road-flow section (docs/OD_FLOW.md) joins the World tab
import { FlowSection, getFlowStore } from "./FlowSection.js";
function FlowSectionGuarded(props) {
  let flow = null;
  try {
    flow = getFlowStore();
  } catch (e) {
    flow = null;
  }
  if (!flow) return <div className="od-note">{t("World.FlowUnavailable")}</div>;
  return <FlowSection {...props} flow={flow} />;
}
worldSections.push(FlowSectionGuarded);
// ODFLOW end

export default function WorldView({ store, st }) {
  const world = store.world || null;
  const ws = useWorldState(world);
  useEffect(() => {
    if (world) world.syncNow();
  }, [world]);
  if (!world || !ws) {
    return <div className="od-note">{t("World.Unavailable")}</div>;
  }
  return (
    <div>
      {worldSections.map((S, i) => (
        <S key={S.worldSectionId || S.name || i} store={store} st={st} world={world} ws={ws} />
      ))}
    </div>
  );
}
