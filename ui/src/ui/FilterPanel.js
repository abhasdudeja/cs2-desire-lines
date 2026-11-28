// The filter sidebar: every filter the user asked for. Changing any control calls store.setFilter, which re-reads the active view after a short pause.
import { h, useState } from "./jsx.js";
import { Section, Chip, Btn, Seg, Dropdown, MultiDropdown, Check } from "./widgets.js";
import { DEFAULT_MODES, PURPOSE_GROUPS, TYPOLOGIES, SLICE_LABELS, modeColor, cap, typeLabel, sliceRangeLabel } from "./widgetsFormat.js";
import { toggled, swapOD, isDefaultFilters, daySpec } from "../lib/filters.js";

/** Day selector: from-day and an optional to-day (a range), with latest / all days shortcuts. */
export function DayPicker({ value, onChange, days, currentDay, allowAll = true, label }) {
  const nums = days.map((d) => d.day);
  const opts = [{ value: "latest", label: "Latest day" }];
  for (const n of [...nums].reverse()) opts.push({ value: n, label: "Day " + n + (n === currentDay ? " (today)" : "") });
  if (allowAll) opts.push({ value: "all", label: "All recorded days" });
  const toOpts = [{ value: null, label: "(single day)" }];
  for (const n of nums) toOpts.push({ value: n, label: "to day " + n });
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
          {sliceRangeLabel(from, to) + (anchor !== null ? "  (click the end slice)" : "  (click start, then end)")}
        </span>
        <Btn small onClick={() => { setAnchor(null); onChange(0, 11); }}>
          All day
        </Btn>
      </div>
    </div>
  );
}

const typeOptions = TYPOLOGIES.map((t) => ({ value: t, label: typeLabel(t) }));

export default function FilterPanel({ store, st }) {
  const f = st.filter;
  const set = (patch) => store.setFilter(patch);
  const days = st.days.body && Array.isArray(st.days.body.days) ? st.days.body.days : [];
  const currentDay = st.days.body ? st.days.body.current_day : undefined;
  const zones = st.catalog.zones;
  const zoneOpts = zones.map((z) => ({ value: z.zone, label: z.zone + (z.kind === "outside" ? " (outside)" : "") }));
  const lineOpts = [{ value: "", label: "(any line)" }, ...st.catalog.lines.map((l) => ({ value: l, label: l }))];
  const modes = st.status.body && Array.isArray(st.status.body.classes) && st.status.body.classes.length ? st.status.body.classes : DEFAULT_MODES;
  const minOpts = [0, 1, 5, 10, 20, 50, 100, 200, 500].map((v) => ({ value: v, label: v === 0 ? "no minimum" : "at least " + v }));
  const topOpts = [5, 8, 10, 12, 15, 20, 30].map((v) => ({ value: v, label: "top " + v }));
  const rowOpts = [100, 300, 600, 1500, 3000].map((v) => ({ value: v, label: v + " rows" }));
  const cmp = f.view === "compare";

  return (
    <div className="od-side">
      <Section title={cmp ? "Day (other views)" : "Day"}>
        <DayPicker value={f.day} onChange={(v) => set({ day: v })} days={days} currentDay={currentDay} />
      </Section>

      <Section title="Time of day (2 h slices)">
        <SliceStrip from={f.sliceFrom} to={f.sliceTo} onChange={(a, b) => set({ sliceFrom: a, sliceTo: b })} />
      </Section>

      <Section title="Origin" right={<span className="od-small">where trips start</span>}>
        <MultiDropdown selected={f.origins} options={zoneOpts} onChange={(v) => set({ origins: v })} anyLabel="Any origin zone" summaryNoun="zones" width={266} />
        <MultiDropdown selected={f.oTypes} options={typeOptions} onChange={(v) => set({ oTypes: v })} anyLabel="Any origin type" summaryNoun="types" width={266} />
      </Section>

      <div className="od-row" style={{ justifyContent: "center", marginTop: "8rem" }}>
        <Btn small onClick={() => { const g = swapOD(f); set({ origins: g.origins, dests: g.dests, oTypes: g.oTypes, dTypes: g.dTypes }); }} title="Swap the origin and destination filters">
          {"⇅  Swap origin / destination"}
        </Btn>
      </div>

      <Section title="Destination" right={<span className="od-small">where trips end</span>}>
        <MultiDropdown selected={f.dests} options={zoneOpts} onChange={(v) => set({ dests: v })} anyLabel="Any destination zone" summaryNoun="zones" width={266} />
        <MultiDropdown selected={f.dTypes} options={typeOptions} onChange={(v) => set({ dTypes: v })} anyLabel="Any destination type" summaryNoun="types" width={266} />
      </Section>

      <Section title="Travel mode">
        <div className="od-chips">
          {modes.map((m) => (
            <Chip key={m} label={cap(m)} color={modeColor(m)} on={f.classes.includes(m)} onClick={() => set({ classes: toggled(f.classes, m) })} />
          ))}
        </div>
        {f.classes.length === 0 ? <div className="od-note">No chip selected = all modes.</div> : null}
      </Section>

      <Section title="Purpose">
        <div className="od-chips">
          {PURPOSE_GROUPS.map((p) => (
            <Chip key={p} label={cap(p)} on={f.purposes.includes(p)} onClick={() => set({ purposes: toggled(f.purposes, p) })} />
          ))}
        </div>
      </Section>

      <Section title="Transit line">
        <Dropdown value={f.line} options={lineOpts} onChange={(v) => set({ line: v })} width={266} up />
      </Section>

      <Section title="Limits and options">
        <div className="od-row">
          <Dropdown value={f.minTrips} options={minOpts} onChange={(v) => set({ minTrips: v })} width={128} up />
          <Dropdown value={f.topN} options={topOpts} onChange={(v) => set({ topN: v })} width={110} up />
        </div>
        <div className="od-row">
          <span className="od-lbl">Direction</span>
          <Seg value={f.direction} onChange={(v) => set({ direction: v })} options={[{ value: "out", label: "Out", title: "trips leaving the chosen zone" }, { value: "in", label: "In", title: "trips arriving" }, { value: "both", label: "Both" }]} />
        </div>
        <div className="od-row">
          <span className="od-lbl">Count</span>
          <Seg value={f.measure} onChange={(v) => set({ measure: v })} options={[{ value: "trips", label: "Trips", title: "unique trips counted" }, { value: "est", label: "Estimate", title: "expanded to all trips" }, { value: "pax", label: "Passengers" }]} />
        </div>
        <Dropdown value={f.tableTop} options={rowOpts} onChange={(v) => set({ tableTop: v })} width={110} up />
        <Check on={f.internal} label="Include trips inside one zone" onChange={(v) => set({ internal: v })} />
      </Section>

      <div className="od-row" style={{ marginTop: "12rem" }}>
        <Btn onClick={() => store.resetFilter()} disabled={isDefaultFilters(f)}>
          Reset filters
        </Btn>
        <span className="od-small">{daySpec(f.day) === "latest" ? "latest day" : ""}</span>
      </div>
    </div>
  );
}
