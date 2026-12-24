// Tests of the road-flow section: the pure model (queries, status view), the store (debounce, follow / own, sends), the game host and the rendered component, all on the real
// output of the C# side (test/fixtures/flow_status.json is assembled around the legend and settings blocks tests/dotnet_odflow --dump-status prints).
import { test, before } from "node:test";
import assert from "node:assert/strict";
import { readFileSync, mkdtempSync } from "node:fs";
import { fileURLToPath, pathToFileURL } from "node:url";
import { dirname, join } from "node:path";
import { tmpdir } from "node:os";
import { createRequire } from "node:module";
import { build } from "esbuild";

import { newFilter } from "../src/lib/filters.js";
import { panelFlowQuery, ownFlowQuery, defaultOwn, sanitizeOwn, queryKey, describeQuery, viewStatus, parseStatus, fmtFlow, clampSetting, FLOW_DEFAULTS } from "../src/lib/flowModel.js";
import { createFlowStore } from "../src/lib/flowStore.js";
import { createFlowGameHost, FLOW_GROUP } from "../src/host/flowHost.js";

const here = dirname(fileURLToPath(import.meta.url));
const require = createRequire(import.meta.url);
const fx = (name) => JSON.parse(readFileSync(join(here, "fixtures", name + ".json"), "utf8"));
const statusText = (patch = {}) => JSON.stringify({ ...fx("flow_status"), ...patch });

let mod;
let ReactDOMServer;
let React;

before(async () => {
  React = require("react");
  ReactDOMServer = require("react-dom/server");
  globalThis.window = globalThis;
  globalThis.React = React;
  const dir = mkdtempSync(join(tmpdir(), "od_flow_test_"));
  const out = join(dir, "flow.mjs");
  await build({
    entryPoints: [join(here, "../src/ui/FlowSection.js")],
    outfile: out,
    bundle: true,
    format: "esm",
    platform: "node",
    jsx: "transform",
    jsxFactory: "h",
    jsxFragment: "Fragment",
    loader: { ".js": "jsx" },
    logLevel: "silent",
    external: ["react"],
  });
  mod = await import(pathToFileURL(out).href);
});

function fakeHost(initialStatus = "") {
  const handlers = [];
  const calls = [];
  return {
    calls,
    initial: { status: initialStatus },
    setSettings: (o) => calls.push(["settings", o]),
    setFilter: (o) => calls.push(["filter", o]),
    enableRecorder: () => calls.push(["recorder"]),
    runNow: () => calls.push(["run"]),
    clear: () => calls.push(["clear"]),
    on(ev, fn) {
      if (ev === "status") handlers.push(fn);
      return () => {};
    },
    push: (text) => handlers.forEach((f) => f(text)),
  };
}

function fakeTimers() {
  const pending = [];
  return {
    pending,
    set(fn) { pending.push(fn); return pending.length; },
    clear(id) { pending[id - 1] = null; },
    run() { const l = pending.splice(0); l.forEach((f) => f && f()); },
  };
}

// ------------------------------------------------------------------------------------------------ pure model
test("the panel's filter becomes the overlay's query: filters kept, table options dropped", () => {
  const f = newFilter();
  f.oTypes = ["res_high"];
  f.dTypes = ["commercial"];
  f.classes = ["car", "bus"];
  f.sliceFrom = 3;
  f.sliceTo = 4;
  f.minTrips = 20;
  f.internal = false;
  f.groupBy = ["purpose"];
  f.measure = "est";
  const q = panelFlowQuery(f);
  assert.deepEqual(q, { slice: "3-4", class: ["car", "bus"], o_type: ["res_high"], d_type: ["commercial"], measure: "est" });
  assert.ok(!("day" in q) && !("by" in q) && !("top" in q) && !("min" in q) && !("internal" in q));
  assert.deepEqual(panelFlowQuery(newFilter()), {}, "no filter, all trips");
  assert.deepEqual(panelFlowQuery(null), {});
});

test("the own filter builds the same query keys and survives hostile input", () => {
  const o = sanitizeOwn({ oTypes: ["res"], dTypes: ["office", 5, ""], classes: ["pedestrian"], sliceFrom: 7, sliceTo: 2, origins: ["Cedar Brook"], measure: "pax", junk: 1 });
  assert.equal(o.sliceFrom, 2);
  assert.equal(o.sliceTo, 7);
  assert.deepEqual(o.dTypes, ["office"]);
  assert.deepEqual(ownFlowQuery(o), { slice: "2-7", class: ["pedestrian"], o_type: ["res"], d_type: ["office"], origin: ["Cedar Brook"], measure: "pax" });
  assert.deepEqual(ownFlowQuery(defaultOwn()), {});
  assert.deepEqual(ownFlowQuery(null), {});
  assert.equal(sanitizeOwn({ measure: "weird" }).measure, "trips");
});

test("queryKey is stable under key order and differs when the filter does", () => {
  assert.equal(queryKey({ a: 1, b: [2] }), queryKey({ b: [2], a: 1 }));
  assert.notEqual(queryKey({ class: ["car"] }), queryKey({ class: ["bus"] }));
  assert.equal(queryKey(null), queryKey({}));
});

test("describeQuery reads like the panel's summary", () => {
  assert.equal(describeQuery({}), "all trips");
  const t = describeQuery({ slice: "3-4", class: ["car"], o_type: ["res_high"], d_type: ["commercial"], origin: ["Cedar Brook"] });
  assert.ok(t.includes("time 06-10") && t.includes("mode Car") && t.includes("from Res high") && t.includes("to Commercial") && t.includes("origin Cedar Brook"), t);
});

test("viewStatus reads the real status: legend stops, window, cost", () => {
  const v = viewStatus(parseStatus(statusText()));
  assert.equal(v.state, "showing");
  assert.equal(v.tone, "ok");
  assert.equal(v.label, "SHOWING");
  assert.ok(v.enabled && v.recorderOn);
  assert.equal(v.legend.stops.length, 5);
  assert.equal(v.legend.stops[0].color, "#3b6fd8");
  assert.equal(v.legend.stops[4].color, "#e0201b");
  assert.ok(v.legend.gradientCss.startsWith("linear-gradient(to right, #3b6fd8 0%"));
  assert.ok(v.legend.gradientCss.includes("#e0201b 100%"));
  assert.equal(v.legend.max, 60);
  assert.equal(v.legend.median, 30.5);
  assert.equal(v.legend.min, 1);
  assert.ok(v.legend.auto);
  assert.equal(v.legend.drawn, 58);
  assert.equal(v.window.inView, 4);
  assert.equal(v.window.size, 6);
  assert.equal(v.cost.matched, 190);
  assert.equal(v.cost.faults, 0);
  assert.ok(v.cyclesText.includes("4 of 6 cycles"));
  assert.equal(v.settings.width_m, 6);
});

test("every state the C# side can report has a label and a tone; unknown or missing input never throws", () => {
  for (const s of ["off", "no_city", "recorder_off", "waiting", "outside_slice", "frozen", "showing", "faulted"]) {
    const v = viewStatus(parseStatus(statusText({ state: s })));
    assert.ok(v.label && v.tone, s);
  }
  assert.equal(viewStatus(parseStatus(statusText({ state: "recorder_off" }))).canEnableRecorder, true);
  assert.equal(viewStatus(parseStatus(statusText({ state: "showing" }))).canEnableRecorder, false);
  assert.equal(viewStatus(null).known, false);
  assert.equal(parseStatus(""), null);
  assert.equal(parseStatus("garbage"), null);
  assert.equal(parseStatus('{"nope":1}'), null);
  const odd = viewStatus({ state: "mystery", legend: { stops: [] }, window: null, cost: null });
  assert.equal(odd.label, "MYSTERY");
  assert.equal(odd.legend, null);
});

test("fmtFlow and clampSetting", () => {
  assert.equal(fmtFlow(0), "0");
  assert.equal(fmtFlow(1234), "1,234");
  assert.equal(fmtFlow(3.75), "3.75");
  assert.equal(fmtFlow(15.25), "15.3");
  assert.equal(clampSetting("window", 99), 24);
  assert.equal(clampSetting("decay", 0), 0.3);
  assert.equal(clampSetting("decay", 5), 1);
  assert.equal(clampSetting("width_m", -4), 1);
  assert.equal(clampSetting("scale_max", -1), 0);
  assert.equal(clampSetting("junctions", true), true);
  assert.equal(FLOW_DEFAULTS.enabled, false, "the overlay starts off");
});

// ------------------------------------------------------------------------------------------------ store
test("following the panel: the filter is sent once, after the debounce, and only when it changed", () => {
  const host = fakeHost();
  const timers = fakeTimers();
  const flow = createFlowStore(host, { timers });
  const f = newFilter();
  f.oTypes = ["res_high"];
  flow.followPanel(f);
  assert.equal(host.calls.length, 0, "nothing before the debounce");
  timers.run();
  assert.deepEqual(host.calls, [["filter", { o_type: ["res_high"] }]]);
  flow.followPanel({ ...f });          // the same filter again
  timers.run();
  assert.equal(host.calls.length, 1, "an identical filter is not sent again");
  f.oTypes = ["res_high", "res_low"];
  flow.followPanel({ ...f, oTypes: [...f.oTypes] });
  flow.followPanel({ ...f, oTypes: [...f.oTypes], dTypes: ["office"] });
  timers.run();
  assert.equal(host.calls.length, 2, "two quick changes make one send");
  assert.deepEqual(host.calls[1], ["filter", { o_type: ["res_high", "res_low"], d_type: ["office"] }]);
});

test("own mode sends the own filter and ignores the panel; switching back follows the panel again", () => {
  const host = fakeHost();
  const timers = fakeTimers();
  const flow = createFlowStore(host, { timers });
  const f = newFilter();
  f.classes = ["bus"];
  flow.followPanel(f);
  timers.run();
  flow.setMode("own");
  assert.deepEqual(host.calls.slice(-1)[0], ["settings", { follow: false }]);
  flow.setOwn({ oTypes: ["res"], dTypes: ["commercial"] });
  timers.run();
  assert.deepEqual(host.calls.slice(-1)[0], ["filter", { o_type: ["res"], d_type: ["commercial"] }]);
  f.classes = ["car"];
  flow.followPanel(f);
  timers.run();
  assert.deepEqual(host.calls.slice(-1)[0], ["filter", { o_type: ["res"], d_type: ["commercial"] }], "a panel change does not leak into the own filter");
  flow.setMode("follow");
  timers.run();
  assert.deepEqual(host.calls.slice(-1)[0], ["filter", { class: ["car"] }]);
  flow.setMode("nonsense");
  assert.equal(flow.getState().mode, "follow");
});

test("switching on sends the filter first, then the switch; settings are clamped; actions are forwarded", () => {
  const host = fakeHost();
  const timers = fakeTimers();
  const flow = createFlowStore(host, { timers });
  const f = newFilter();
  f.dTypes = ["office"];
  flow.followPanel(f);
  flow.setEnabled(true);
  assert.deepEqual(host.calls, [["filter", { d_type: ["office"] }], ["settings", { enabled: true }]]);
  flow.patchSettings({ window: 99, width_m: 8, junctions: false });
  assert.deepEqual(host.calls.slice(-1)[0], ["settings", { window: 24, width_m: 8, junctions: false }]);
  flow.enableRecorder();
  flow.runNow();
  flow.clear();
  assert.deepEqual(host.calls.slice(-3), [["recorder"], ["run"], ["clear"]]);
  flow.setEnabled(false);
  assert.deepEqual(host.calls.slice(-1)[0], ["settings", { enabled: false }]);
});

test("the status binding feeds the state; a status that is not ours is ignored; dispose stops everything", () => {
  const host = fakeHost(statusText({ state: "waiting" }));
  const flow = createFlowStore(host, { timers: fakeTimers() });
  assert.equal(flow.getState().status.state, "waiting");
  let seen = 0;
  flow.subscribe(() => seen++);
  host.push(statusText({ state: "showing" }));
  assert.equal(flow.getState().status.state, "showing");
  host.push("garbage");
  assert.equal(flow.getState().status.state, "showing");
  assert.ok(seen >= 1);
  assert.equal(flow.view().label, "SHOWING");
  flow.dispose();
  host.push(statusText({ state: "off" }));
  assert.equal(flow.getState().status.state, "showing");
});

test("a UI reload with the overlay already on re-sends the filter once the section is back", () => {
  const host = fakeHost(statusText());
  const timers = fakeTimers();
  const flow = createFlowStore(host, { timers });
  flow.onMounted();
  assert.equal(host.calls.length, 0);
  timers.run();
  assert.equal(host.calls.length, 1);
  assert.equal(host.calls[0][0], "filter");
});

// ------------------------------------------------------------------------------------------------ game host
test("the game host binds the CS2OdFlow group and calls the triggers with JSON text", () => {
  const bound = {};
  const calls = [];
  const api = {
    bindValue(group, name, fallback) {
      assert.equal(group, FLOW_GROUP);
      assert.equal(group, "CS2OdFlow");
      const b = { value: fallback, listeners: [], subscribe(fn) { this.listeners.push(fn); return { value: statusText(), dispose() {} }; } };
      bound[name] = b;
      return b;
    },
    trigger(...args) { calls.push(args); },
  };
  const host = createFlowGameHost(api);
  assert.ok(bound.status);
  assert.equal(parseStatus(host.initial.status).state, "showing");
  const got = [];
  host.on("status", (t) => got.push(t));
  bound.status.listeners.forEach((f) => f(statusText({ state: "waiting" })));
  assert.equal(got.length, 1);
  host.setSettings({ enabled: true });
  host.setFilter({ class: ["car"] });
  host.enableRecorder();
  host.runNow();
  host.clear();
  assert.deepEqual(calls, [
    [FLOW_GROUP, "SetSettings", '{"enabled":true}'],
    [FLOW_GROUP, "SetFilter", '{"class":["car"]}'],
    [FLOW_GROUP, "EnableRecorder"],
    [FLOW_GROUP, "RunNow"],
    [FLOW_GROUP, "Clear"],
  ]);
  host.dispose();
});

// ------------------------------------------------------------------------------------------------ component
function render(flow, st) {
  const el = React.createElement(mod.FlowSection, { flow, st });
  return ReactDOMServer.renderToStaticMarkup(el);
}

test("the section renders the switch, the filter in words, the window, the look and the legend", () => {
  const host = fakeHost(statusText());
  const flow = createFlowStore(host, { timers: fakeTimers() });
  const f = newFilter();
  f.oTypes = ["res_high"];
  f.dTypes = ["commercial"];
  flow.followPanel(f);
  const html = render(flow, { filter: f, catalog: { zones: [{ zone: "Cedar Brook", kind: "district" }] } });
  assert.ok(html.includes("Road flow on the map"));
  assert.ok(html.includes("SHOWING"));
  assert.ok(html.includes("Switch the overlay off"), "the overlay is on in the fixture");
  assert.ok(html.includes("Follow the OD panel") && html.includes("Own filter"));
  assert.ok(html.includes("from Res high") && html.includes("to Commercial"), "the filter the overlay follows, in words");
  assert.ok(html.includes("Last") && html.includes("Fade older"));
  assert.ok(html.includes("Colour scale") && html.includes("Draw at most"));
  assert.ok(html.includes("Include the lanes inside junctions"));
  assert.ok(html.includes("Legend:") && html.includes("linear-gradient(to right, #3b6fd8 0%"), "the legend bar");
  assert.ok(html.includes("weakest") && html.includes("median") && html.includes("strongest"));
  assert.ok(html.includes("30.5") && html.includes(">60<") || html.includes("<b>60</b>"), "median and strongest values");
  assert.ok(html.includes("58 drawn"), "drawn count");
  assert.ok(html.includes("Last cycle: 21,870 trips offered, 190 matched"), "the cost line");
});

test("the recorder-off state offers the button; the faulted state shows the reason", () => {
  const flow = createFlowStore(fakeHost(statusText({ state: "recorder_off", message: "The OD recorder is off. The overlay is fed by it: switch it on." })), { timers: fakeTimers() });
  const html = render(flow, null);
  assert.ok(html.includes("RECORDER OFF") && html.includes("Switch the OD recorder on"));
  const bad = createFlowStore(fakeHost(statusText({ state: "faulted", message: "Drawing was switched off after 5 faults: boom" })), { timers: fakeTimers() });
  const h2 = render(bad, null);
  assert.ok(h2.includes("FAULT") && h2.includes("boom") && !h2.includes("Switch the OD recorder on"));
});

test("own mode shows the editors; before the first status the section still renders", () => {
  const flow = createFlowStore(fakeHost(""), { timers: fakeTimers() });
  flow.setMode("own");
  const html = render(flow, { filter: newFilter(), catalog: { zones: [{ zone: "Cedar Brook", kind: "district" }, { zone: "outside", kind: "outside" }] } });
  assert.ok(html.includes("WAITING FOR THE GAME"));
  assert.ok(html.includes("Any origin type") && html.includes("Any destination type") && html.includes("Any origin zone"));
  assert.ok(html.includes("Travel mode") && html.includes("Purpose") && html.includes("Time of day"));
  assert.ok(html.includes("Show road flow on the map"), "off: the button offers to switch on");
  assert.ok(!html.includes("Legend:"));
});

test("the section descriptor is what a world tab lists", () => {
  assert.equal(mod.flowSection.id, "flow");
  assert.equal(mod.flowSection.title, "Road flow");
  assert.equal(typeof mod.flowSection.Component, "function");
  assert.equal(mod.default, mod.FlowSection);
});

test("the either-end district filter reaches the road flow, in follow mode and in the own filter", () => {
  const f = newFilter();
  f.anyZones = ["Cedar Brook"];
  assert.deepEqual(panelFlowQuery(f), { any_zone: ["Cedar Brook"] });
  assert.deepEqual(ownFlowQuery({ anyZones: ["Cedar Brook", 5] }), { any_zone: ["Cedar Brook"] });
  assert.equal(describeQuery({ any_zone: ["Cedar Brook"] }), "zone Cedar Brook");
});
