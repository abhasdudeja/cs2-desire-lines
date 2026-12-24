// Small building blocks of the panel. Plain DOM elements and flexbox only: nothing here depends on a game component, so a change in the game's UI library
// cannot break the layout. Clicks only (no text input, no native select): typing into a game UI would also trigger the game's hotkeys.
import { h, useState } from "./jsx.js";
import { ScrollArea } from "./ScrollArea.js";
import { modeColor, modeLabel, modeLabelOrder } from "./widgetsFormat.js";
import { modeEntries } from "../lib/aggregate.js";
import { stepZone } from "../lib/filters.js";
import { t } from "./i18nUi.js";

// Drawn symbols: the game's font has no arrow / check / swap / cross glyphs (they came out as empty boxes), so they are CSS shapes (see docs/COHTML_NOTES.md).
/** A small chevron; dir = down | up | left | right. */
// Height of an open dropdown list: the game's Scrollable takes its size from its box, and a box with only a max-height collapsed to two rows in the game (2026-11-28).
const DD_ROW = 27;
const DD_MAX = 260;
function ddHeight(rows) {
  return Math.min(DD_MAX, rows * DD_ROW + 10) + "rem";
}

export function Chev({ dir }) {
  return <i className={"od-chev " + (dir || "down")} />;
}
export function Tick() {
  return <i className="od-tick" />;
}
export function SwapIcon() {
  return (
    <span className="od-swap">
      <Chev dir="up" />
      <Chev dir="down" />
    </span>
  );
}
export function CrossIcon() {
  return (
    <span className="od-cross">
      <i className="a" />
      <i className="b" />
    </span>
  );
}
/** A thin vertical rule between the parts of a line (replaces the middle dot). */
export function Sep() {
  return <span className="od-sep" />;
}

export function Section({ title, right, children }) {
  return (
    <div className="od-sec">
      <div className="od-sec-t">
        <span>{title}</span>
        <span className="od-spacer" />
        {right}
      </div>
      {children}
    </div>
  );
}

export function Chip({ label, on, onClick, color, title }) {
  return (
    <div className={"od-chip" + (on ? " on" : "")} onClick={onClick} title={title}>
      {color ? <span className="od-dot" style={{ background: color }} /> : null}
      <span>{label}</span>
    </div>
  );
}

export function Btn({ children, onClick, primary, disabled, small, title }) {
  return (
    <div className={"od-btn" + (primary ? " pri" : "") + (disabled ? " off" : "") + (small ? " sm" : "")} onClick={disabled ? undefined : onClick} title={title}>
      {children}
    </div>
  );
}

/** Previous / next district buttons beside a zone dropdown; each tooltip names the district it goes to. */
export function ZoneStepper({ zones, value, onChange }) {
  const btn = (step, dir, key) => {
    const to = stepZone(zones, value, step);
    return (
      <Btn small disabled={!to} onClick={() => onChange(to)} title={to ? t(key, { ZONE: to }) : undefined}>
        <span className="od-step"><Chev dir={dir} /></span>
      </Btn>
    );
  };
  return (
    <div className="od-row" style={{ marginLeft: "6rem", flex: "0 0 auto" }}>
      {btn(-1, "left", "Widget.PrevZone")}
      {btn(1, "right", "Widget.NextZone")}
    </div>
  );
}

export function Seg({ options, value, onChange }) {
  return (
    <div className="od-seg">
      {options.map((o) => (
        <div key={o.value} className={o.value === value ? "on" : ""} onClick={() => onChange(o.value)} title={o.title}>
          {o.label}
        </div>
      ))}
    </div>
  );
}

/** A dropdown that opens a list under (or over) its button; closes on a click anywhere else. options: [{ value, label, color? }]. */
export function Dropdown({ value, options, onChange, width, up, disabled, placeholder }) {
  const [open, setOpen] = useState(false);
  const cur = options.find((o) => o.value === value);
  return (
    <div className="od-dd" style={width ? { width: width + "rem" } : undefined}>
      <div className={"od-dd-b" + (disabled ? " off" : "")} onClick={() => !disabled && setOpen(!open)}>
        <span>{cur ? cur.label : placeholder || "-"}</span>
        <Chev dir="down" />
      </div>
      {open ? <div className="od-dd-ov" onClick={() => setOpen(false)} /> : null}
      {open ? (
        <ScrollArea className={"od-dd-l" + (up ? " up" : "")} innerClassName="od-dd-in" style={{ height: ddHeight(options.length) }}>
          {options.map((o) => (
            <div
              key={String(o.value)}
              className={"od-dd-i" + (o.value === value ? " on" : "")}
              onClick={() => {
                setOpen(false);
                onChange(o.value);
              }}
            >
              {o.color ? <span className="od-dot" style={{ background: o.color }} /> : null}
              {o.label}
            </div>
          ))}
        </ScrollArea>
      ) : null}
    </div>
  );
}

/** Multi-select dropdown: a list of check boxes that stays open until a click elsewhere. selected: string[]; summary: label when nothing / many are chosen. */
export function MultiDropdown({ selected, options, onChange, anyLabel, width, up, summaryKey }) {
  const [open, setOpen] = useState(false);
  const label =
    selected.length === 0
      ? anyLabel
      : selected.length === 1
        ? (options.find((o) => o.value === selected[0]) || { label: selected[0] }).label
        : t(summaryKey || "Widget.Selected", { COUNT: selected.length });
  const toggle = (v) => onChange(selected.includes(v) ? selected.filter((x) => x !== v) : [...selected, v]);
  return (
    <div className="od-dd" style={width ? { width: width + "rem" } : undefined}>
      <div className="od-dd-b" onClick={() => setOpen(!open)}>
        <span className={selected.length ? "" : "od-small"}>{label}</span>
        <Chev dir="down" />
      </div>
      {open ? <div className="od-dd-ov" onClick={() => setOpen(false)} /> : null}
      {open ? (
        <ScrollArea className={"od-dd-l" + (up ? " up" : "")} innerClassName="od-dd-in" style={{ height: ddHeight(options.length + 1) }}>
          <div className="od-dd-i" onClick={() => onChange([])}>
            <span className="od-small">{t("Widget.Clear", { ANY: anyLabel })}</span>
          </div>
          {options.map((o) => {
            const on = selected.includes(o.value);
            return (
              <div key={o.value} className={"od-dd-i" + (on ? " on" : "")} onClick={() => toggle(o.value)}>
                <span className={"od-ck" + (on ? " on" : "")}>{on ? <Tick /> : null}</span>
                {o.color ? <span className="od-dot" style={{ background: o.color }} /> : null}
                {o.label}
              </div>
            );
          })}
        </ScrollArea>
      ) : null}
    </div>
  );
}

export function Check({ on, label, onChange }) {
  return (
    <div className="od-row" style={{ cursor: "pointer", marginBottom: "4rem" }} onClick={() => onChange(!on)}>
      <span className={"od-ck" + (on ? " on" : "")}>{on ? <Tick /> : null}</span>
      <span>{label}</span>
    </div>
  );
}

/** Stacked bar of a mode map { mode: value }. */
export function ModeBar({ modes, title }) {
  const entries = modeEntries(modes);
  return (
    <div className="od-bar" title={title || entries.map((e) => modeLabel(e[0]) + " " + Math.round(e[2] * 100) + "%").join("  ")}>
      {entries.map(([m, , s]) => (
        <div key={m} style={{ width: s * 100 + "%", background: modeColor(m) }} />
      ))}
    </div>
  );
}

/** Colour key for the modes present in a map (or the given list). */
export function ModeLegend({ modes, list }) {
  const names = list || modeEntries(modes).map((e) => e[0]);
  return (
    <div className="od-legend">
      {modeLabelOrder(names).map((m) => (
        <div key={m}>
          <span className="od-dot" style={{ background: modeColor(m) }} />
          {modeLabel(m)}
        </div>
      ))}
    </div>
  );
}

export function ShareBar({ share, text }) {
  const w = Math.max(0, Math.min(1, share));
  return (
    <div className="od-share">
      <i style={{ width: w * 100 + "%" }} />
      <span>{text}</span>
    </div>
  );
}

export function Message({ kind, title, children }) {
  return (
    <div className={"od-msg" + (kind ? " " + kind : "")}>
      {title ? <h4>{title}</h4> : null}
      <div>{children}</div>
    </div>
  );
}

export function Kpi({ label, value, sub, cls }) {
  return (
    <div className="od-kpi">
      <div className="l">{label}</div>
      <div className={"v" + (cls ? " " + cls : "")}>{value}</div>
      {sub ? <div className="s">{sub}</div> : null}
    </div>
  );
}
