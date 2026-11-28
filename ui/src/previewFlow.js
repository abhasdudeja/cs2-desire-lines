// Entry of the road-flow section's browser preview (preview/flow_preview.js, page preview/flow.html): the real FlowSection component on a FAKE game host that answers like the C# side
// (OdFlowHost.StatusJson) so the layout can be looked at and clicked without the game. ?state=showing|off|recorder_off|waiting|outside_slice|frozen|faulted|no_city
import { h } from "./ui/jsx.js";
import { createFlowStore } from "./lib/flowStore.js";
import { FlowSection } from "./ui/FlowSection.js";
import { newFilter } from "./lib/filters.js";
import { applyLocaleParam } from "./lib/i18nAll.js";

const params = new URLSearchParams(window.location.search);
applyLocaleParam(window.location.search); // ?locale=fr-FR | pseudo | en-US
const stateName = params.get("state") || "showing";

const stops = [0, 0.25, 0.5, 0.75, 1].map((t) => ({ t, value: Math.round(60 * t * t * 100) / 100, color: ["#3b6fd8", "#19b5c8", "#f2e23b", "#ff8a1f", "#e0201b"][Math.round(t * 4)], width_m: 1.8 + 4.2 * t, alpha: 0.38 + 0.47 * t }));
const messages = {
  off: "The overlay is off.",
  no_city: "No city is loaded: the OD recorder is not running.",
  recorder_off: "The OD recorder is off. The overlay is fed by it: switch it on.",
  waiting: "Waiting for the next recorder cycle (every 20 game minutes).",
  outside_slice: "The game clock (14-16) is outside the chosen time slice: nothing is recorded until the slice starts.",
  frozen: "Showing the last window inside the time slice; the clock (14-16) is outside it.",
  showing: "Showing the last 4 cycles.",
  faulted: "Drawing was switched off after 5 faults: preview fault",
};

let settings = { enabled: stateName !== "off", window: 6, decay: 1, max_edges: 20000, max_curves: 2000, max_path_elements: 800, junctions: true, riders: false, width_m: 6, opacity: 0.85, y_lift: 0.3, projected: false, scale_max: 0, scale_mode: "sqrt", min_value: 0, follow: true };
let filter = {};
const handlers = [];
const calls = [];

function status() {
  const showing = ["showing", "frozen"].includes(stateName) && settings.enabled;
  return JSON.stringify({
    state: settings.enabled ? stateName : "off",
    message: messages[settings.enabled ? stateName : "off"],
    version: 3, config_version: 1, settings,
    filter_text: "origin type res_high, dest type commercial, mode car", measure: "trips", filter,
    recorder_enabled: stateName !== "recorder_off", cycle_in_progress: false, clock_slice: 7, clock_in_slice: stateName !== "outside_slice",
    window: { size: settings.window, in_view: showing ? Math.min(4, settings.window) : 0, decay: settings.decay, trips_in_view: showing ? 812 : 0, last_cycle_trips: showing ? 190 : 0, last_cycle_slice: 3, cycles_skipped_out_of_slice: 2 },
    legend: { measure: "trips", min: showing ? 1 : 0, median: showing ? 30.5 : 0, max: showing ? 60 : 0, total: 1830, scale_max: settings.scale_max > 0 ? settings.scale_max : 60, scale_mode: settings.scale_mode, auto_scale: settings.scale_max <= 0, pieces: showing ? 1430 : 0, drawn: showing ? Math.min(1430, settings.max_curves) : 0, stops },
    cost: { hook_ms_last_cycle: 41.5, hook_ms_worst_cycle: 63.2, offered_last_cycle: 21870, matched_last_cycle: 190, elements_last_cycle: 20450, truncated_trips_last_cycle: 0, render_build_ms: 0.31, merge_step_ms_worst: 1.4, pieces_overflow: 0, pieces_dropped_weak: 0, observer_faults: 0, render_faults: 0 },
  });
}

const host = {
  initial: { status: status() },
  setSettings(o) { calls.push(["settings", o]); settings = { ...settings, ...o }; push(); },
  setFilter(o) { calls.push(["filter", o]); filter = o; push(); },
  enableRecorder() { calls.push(["recorder"]); },
  runNow() { calls.push(["run"]); },
  clear() { calls.push(["clear"]); },
  on(ev, fn) { if (ev === "status") handlers.push(fn); return () => {}; },
};
function push() { const t = status(); handlers.forEach((f) => f(t)); }

const flow = createFlowStore(host, { debounceMs: 150 });
window.__flow = flow;
window.__flowCalls = calls;
const pf = newFilter();
pf.oTypes = ["res_high"];
pf.dTypes = ["commercial"];
pf.classes = ["car"];
const st = { filter: pf, catalog: { zones: [{ zone: "Cedar Brook", kind: "district" }, { zone: "Maple Junction", kind: "district" }, { zone: "outside", kind: "outside" }] } };
const el = document.getElementById("root");
window.ReactDOM.createRoot(el).render(h("div", { className: "od-root", style: { width: "900rem", margin: "16rem", background: "rgba(24,32,50,0.94)", padding: "12rem", borderRadius: "8rem" } }, h(FlowSection, { flow, st })));
