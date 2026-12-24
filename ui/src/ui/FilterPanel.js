// The filter sidebar: every filter the user asked for. Changing any control calls store.setFilter, which re-reads the active view after a short pause.
import { ScrollArea } from "./ScrollArea.js";
import { h, useState } from "./jsx.js";
import { Section, Chip, Btn, Seg, Dropdown, MultiDropdown, Check, SwapIcon } from "./widgets.js";
import { DEFAULT_MODES, PURPOSE_GROUPS, TYPOLOGIES, SLICE_LABELS, modeColor, modeLabel, purposeLabel, typeLabel, sliceRangeLabel } from "./widgetsFormat.js";
import { toggled, swapOD, isDefaultFilters, daySpec } from "../lib/filters.js";
import { t } from "./i18nUi.js";

/** The three count options of the "Count" switch (trips / estimate / passengers), shared with the road-flow section's own filter. */
export function measureOptions() {
  return [{ value: "trips", label: t("Measure.Trips"), title: t("Measure.TripsTip") }, { value: "est", label: t("Measure.Est"), title: t("Measure.EstTip") }, { value: "pax", label: t("Measure.Pax") }];
}

/** Day selector: from-day and an optional to-day (a range), with latest / all days shortcuts. */
export function DayPicker({ value, onChange, days, currentDay, allowAll = true, label }) {
  const nums = days.map((d) => d.day);
  const opts = [{ value: "latest", label: t("Day.Latest") }];
  for (const n of [...nums].reverse()) opts.push({ value: n, label: t(n === currentDay ? "Day.OptionToday" : "Day.Option", { DAY: String(n) }) });
  if (allowAll) opts.push({ value: "all", label: t("Day.All") });
  const toOpts = [{ value: null, label: t("Day.Single") }];
  for (const n of nums) toOpts.push({ value: n, label: t("Day.To", { DAY: String(n) }) });
  const isNum = typeof value.from === "number";
  return (
    <div>
      {label ? <div className="od-lbl">{label}</div> : null}
      <div className="od-row">
        <Dropdown value={value.from} options={opts} onChange={(v) => onChange({ from: v, to: typeof v === "number" ? value.to : null })} width={142} />
        {isNum ? <Dropdown value={value.to} options={toOpts} onChange={(v) => onChange({ from: value.from, to: v })} width={116} /> : null}
      </div>
    </div>
  );
}

export function SliceStrip({ from, to, onChange }) {
  const [anchor, setAnchor] = useState(null);
  const click = (i) => {
    if (anchor === null) {
      setAnchor(i);
      onChange(i, i);
    } else {
      onChange(Math.min(anchor, i), Math.max(anchor, i));
      setAnchor(null);
    }
  };
  return (
    <div>
      <div className="od-strip">
        {SLICE_LABELS.map((l, i) => (
          <div key={l} className={"od-sl" + (i >= from && i <= to ? " on" : "") + (anchor === i ? " anchor" : "")} onClick={() => click(i)} title={l}>
            {i % 2 === 0 ? l.slice(0, 2) : ""}
          </div>
        ))}
      </div>
      <div className="od-row">
        <span className="od-small" style={{ flex: "1 1 auto" }}>
          {sliceRangeLabel(from, to) + " " + t(anchor !== null ? "Filter.Time.ClickEnd" : "Filter.Time.ClickStart")}
        </span>
        <Btn small onClick={() => { setAnchor(null); onChange(0, 11); }}>
          {t("Filter.Time.AllDay")}
        </Btn>
      </div>
    </div>
  );
}

export default function FilterPanel({ store, st }) {
  const f = st.filter;
  const set = (patch) => store.setFilter(patch);
  const days = st.days.body && Array.isArray(st.days.body.days) ? st.days.body.days : [];
  const currentDay = st.days.body ? st.days.body.current_day : undefined;
  const zones = st.catalog.zones;
  const typeOptions = TYPOLOGIES.map((ty) => ({ value: ty, label: typeLabel(ty) }));
  const zoneOpts = zones.map((z) => ({ value: z.zone, label: z.kind === "outside" ? t("Zone.OutsideOption", { ZONE: z.zone }) : z.zone }));
  const lineOpts = [{ value: "", label: t("Filter.Line.Any") }, ...st.catalog.lines.map((l) => ({ value: l, label: l }))];
  const modes = st.status.body && Array.isArray(st.status.body.classes) && st.status.body.classes.length ? st.status.body.classes : DEFAULT_MODES;
  const minOpts = [0, 1, 5, 10, 20, 50, 100, 200, 500].map((v) => ({ value: v, label: v === 0 ? t("Filter.Min.None") : t("Filter.Min.AtLeast", { N: String(v) }) }));
  const topOpts = [5, 8, 10, 12, 15, 20, 30].map((v) => ({ value: v, label: t("Filter.Top.Option", { N: String(v) }) }));
  const rowOpts = [100, 300, 600, 1500, 3000].map((v) => ({ value: v, label: t("Filter.Rows.Option", { N: String(v) }) }));
  const cmp = f.view === "compare";

  return (
    <ScrollArea className="od-side" innerClassName="od-side-in">
      <Section title={cmp ? t("Filter.Day.TitleCompare") : t("Filter.Day.Title")}>
        <DayPicker value={f.day} onChange={(v) => set({ day: v })} days={days} currentDay={currentDay} />
      </Section>

      <Section title={t("Filter.Time.Title")}>
        <SliceStrip from={f.sliceFrom} to={f.sliceTo} onChange={(a, b) => set({ sliceFrom: a, sliceTo: b })} />
      </Section>

      <Section title={t("Filter.Any.Title")} right={<span className="od-small">{t("Filter.Any.Hint")}</span>}>
        <MultiDropdown selected={f.anyZones} options={zoneOpts} onChange={(v) => set({ anyZones: v })} anyLabel={t("Filter.Any.AnyZone")} summaryKey="Widget.Zones" width={266} />
      </Section>

      <Section title={t("Filter.Origin.Title")} right={<span className="od-small">{t("Filter.Origin.Hint")}</span>}>
        <MultiDropdown selected={f.origins} options={zoneOpts} onChange={(v) => set({ origins: v })} anyLabel={t("Filter.Origin.AnyZone")} summaryKey="Widget.Zones" width={266} />
        <MultiDropdown selected={f.oTypes} options={typeOptions} onChange={(v) => set({ oTypes: v })} anyLabel={t("Filter.Origin.AnyType")} summaryKey="Widget.Types" width={266} />
      </Section>

      <div className="od-row" style={{ justifyContent: "center", marginTop: "8rem" }}>
        <Btn small onClick={() => { const g = swapOD(f); set({ origins: g.origins, dests: g.dests, oTypes: g.oTypes, dTypes: g.dTypes }); }} title={t("Filter.SwapTip")}>
          <SwapIcon />
          {t("Filter.Swap")}
        </Btn>
      </div>

      <Section title={t("Filter.Dest.Title")} right={<span className="od-small">{t("Filter.Dest.Hint")}</span>}>
        <MultiDropdown selected={f.dests} options={zoneOpts} onChange={(v) => set({ dests: v })} anyLabel={t("Filter.Dest.AnyZone")} summaryKey="Widget.Zones" width={266} />
        <MultiDropdown selected={f.dTypes} options={typeOptions} onChange={(v) => set({ dTypes: v })} anyLabel={t("Filter.Dest.AnyType")} summaryKey="Widget.Types" width={266} />
      </Section>

      <Section title={t("Filter.Mode.Title")}>
        <div className="od-chips">
          {modes.map((m) => (
            <Chip key={m} label={modeLabel(m)} color={modeColor(m)} on={f.classes.includes(m)} onClick={() => set({ classes: toggled(f.classes, m) })} />
          ))}
        </div>
        {f.classes.length === 0 ? <div className="od-note">{t("Filter.Mode.NoneSelected")}</div> : null}
      </Section>

      <Section title={t("Filter.Purpose.Title")}>
        <div className="od-chips">
          {PURPOSE_GROUPS.map((p) => (
            <Chip key={p} label={purposeLabel(p)} on={f.purposes.includes(p)} onClick={() => set({ purposes: toggled(f.purposes, p) })} />
          ))}
        </div>
      </Section>

      <Section title={t("Filter.Line.Title")}>
        <Dropdown value={f.line} options={lineOpts} onChange={(v) => set({ line: v })} width={266} up />
      </Section>

      <Section title={t("Filter.Limits.Title")}>
        <div className="od-row">
          <Dropdown value={f.minTrips} options={minOpts} onChange={(v) => set({ minTrips: v })} width={128} up />
          <Dropdown value={f.topN} options={topOpts} onChange={(v) => set({ topN: v })} width={110} up />
        </div>
        <div className="od-row">
          <span className="od-lbl">{t("Filter.Direction.Label")}</span>
          <Seg value={f.direction} onChange={(v) => set({ direction: v })} options={[{ value: "out", label: t("Direction.Out"), title: t("Direction.OutTip") }, { value: "in", label: t("Direction.In"), title: t("Direction.InTip") }, { value: "both", label: t("Direction.Both") }]} />
        </div>
        <div className="od-row">
          <span className="od-lbl">{t("Filter.Count.Label")}</span>
          <Seg value={f.measure} onChange={(v) => set({ measure: v })} options={measureOptions()} />
        </div>
        <Dropdown value={f.tableTop} options={rowOpts} onChange={(v) => set({ tableTop: v })} width={110} up />
        <Check on={f.internal} label={t("Filter.Internal")} onChange={(v) => set({ internal: v })} />
      </Section>

      <div className="od-row" style={{ marginTop: "12rem" }}>
        <Btn onClick={() => store.resetFilter()} disabled={isDefaultFilters(f)}>
          {t("Filter.Reset")}
        </Btn>
        <span className="od-small">{daySpec(f.day) === "latest" ? t("Day.LatestLower") : ""}</span>
      </div>
    </ScrollArea>
  );
}
