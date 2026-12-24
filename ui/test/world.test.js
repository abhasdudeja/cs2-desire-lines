// The World tab (in-world OD arcs): query building, the world store and its sync with the panel store, the game host against a fake cs2/api, and the rendered tab.
import { test, before } from "node:test";
import assert from "node:assert/strict";
import { readFileSync, mkdtempSync } from "node:fs";
import { fileURLToPath, pathToFileURL } from "node:url";
import { dirname, join } from "node:path";
import { tmpdir } from "node:os";
import { createRequire } from "node:module";
import { build } from "esbuild";

import { createStore } from "../src/lib/store.js";
import { newFilter, toQuery } from "../src/lib/filters.js";
import { MODE_COLORS } from "../src/lib/format.js";
import { worldQueries, queriesSignature, describeStatus, parseStatus, nearestStep, clampPct, legendText, MAX_ARCS, WORLD_GROUP, WIDTH_STEPS } from "../src/lib/world.js";
import { createWorldStore } from "../src/lib/worldStore.js";
import { createWorldGameHost, createWorldPreviewHost } from "../src/host/worldHost.js";

const here = dirname(fileURLToPath(import.meta.url));
const require = createRequire(import.meta.url);
const fx = (name) => JSON.parse(readFileSync(join(here, "fixtures", name + ".json"), "utf8"));

function fakeTimers() {
  let id = 0;
  const tasks = new Map();
  return {
    set: (f, ms) => { tasks.set(++id, { f, ms }); return id; },
    clear: (t) => tasks.delete(t),
    runAll() { const list = [...tasks.entries()]; tasks.clear(); for (const [, t] of list) t.f(); },
    count: () => tasks.size,
  };
}

function panelHost() {
  const handlers = {};
  return {
    log: [],
    initial: { open: true, source: "real", state: "" },
    request(seq, kind, query) { this.log.push({ seq, kind, query }); },
    exportFile() {}, setOpen() {}, saveState() {}, setDemo() {},
    on(ev, fn) { (handlers[ev] = handlers[ev] || []).push(fn); return () => {}; },
  };
}

function fakeWorldHost(initial = {}) {
  const handlers = {};
  const calls = [];
  const rec = (name) => (...a) => { calls.push([name, ...a]); };
  return {
    calls,
    initial: { enabled: false, mode: "centre", widthPct: 100, opacityPct: 80, markers: true, drape: "lifted", status: "", ...initial },
    setEnabled: rec("setEnabled"), setMode: rec("setMode"), setWidthPct: rec("setWidthPct"), setOpacityPct: rec("setOpacityPct"), setMarkers: rec("setMarkers"),
    setDrape: rec("setDrape"), setQueries: rec("setQueries"), resetGuard: rec("resetGuard"),
    on(ev, fn) { (handlers[ev] = handlers[ev] || []).push(fn); return () => {}; },
    emit(ev, v) { (handlers[ev] || []).forEach((f) => f(v)); },
    of: (name) => calls.filter((c) => c[0] === name),
  };
}

test("worldQueries: the spider read has no radar, the matrix read has no extra dimensions, no intra-zone rows and at most 150 pairs", () => {
  const f = newFilter();
  f.centre = "Downtown";
  f.direction = "out";
  f.classes = ["car", "bus"];
  f.sliceFrom = 6;
  f.sliceTo = 8;
  f.groupBy = ["purpose", "slice"];
  f.tableTop = 3000;
  const q = worldQueries(f);
  assert.equal(q.spider.zone, "Downtown");
  assert.equal(q.spider.direction, "out");
  assert.equal(q.spider.radar, "none");
  assert.deepEqual(q.spider.class, ["car", "bus"]);
  assert.equal(q.spider.slice, "6-8");
  assert.equal(q.matrix.by, undefined);
  assert.equal(q.matrix.internal, false);
  assert.equal(q.matrix.top, MAX_ARCS);
  assert.deepEqual(q.matrix.class, ["car", "bus"], "the panel's mode filter applies to the pair read too");
  assert.equal(q.matrix.day, "latest");
  // the panel's own queries are untouched (the helper copies)
  assert.deepEqual(toQuery(f, "matrix").by, ["class", "purpose", "slice"]);
});

test("worldQueries: the same filters give the same signature, any filter change changes it", () => {
  const f = newFilter();
  f.centre = "Downtown";
  const a = queriesSignature(worldQueries(f));
  assert.equal(queriesSignature(worldQueries(f)), a);
  const g = newFilter();
  g.centre = "Riverside";
  assert.notEqual(queriesSignature(worldQueries(g)), a);
  const h = newFilter();
  h.centre = "Downtown";
  h.purposes = ["work"];
  assert.notEqual(queriesSignature(worldQueries(h)), a);
});

test("status texts and helpers", () => {
  assert.equal(parseStatus("nope"), null);
  assert.equal(parseStatus(""), null);
  assert.equal(describeStatus(null, false).title, "Off");
  assert.equal(describeStatus({ state: "ok", message: "5 arcs", fetch_ms: 1.234, build_ms: 0.5 }, true).tone, "ok");
  assert.match(describeStatus({ state: "ok", message: "5 arcs", fetch_ms: 1.234, build_ms: 0.5 }, true).detail, /read 1\.2 ms/);
  assert.equal(describeStatus({ state: "disabled", message: "x" }, false).tone, "bad");
  assert.equal(describeStatus({ state: "demo", message: "x" }, true).tone, "warn");
  assert.equal(nearestStep(WIDTH_STEPS, 120), 100);
  assert.equal(nearestStep(WIDTH_STEPS, 999), 300);
  assert.equal(clampPct(1000, 25, 400, 100), 400);
  assert.equal(clampPct("x", 25, 400, 100), 100);
  assert.match(legendText("centre", "out"), /out of the centre/);
  assert.match(legendText("pairs", "both"), /origin to destination/);
});

test("the C# mode palette equals the panel's MODE_COLORS", () => {
  const cs = readFileSync(join(here, "../../src/CS2Od/World/OdWorldTypes.cs"), "utf8");
  const names = [...cs.match(/Names = \{([^}]*)\}/)[1].matchAll(/"([^"]+)"/g)].map((m) => m[1]);
  const hex = [...cs.match(/Hex = \{([^}]*)\}/)[1].matchAll(/"([^"]+)"/g)].map((m) => m[1]);
  assert.equal(names.length, hex.length);
  assert.deepEqual(Object.keys(MODE_COLORS), names);
  names.forEach((n, i) => assert.equal(hex[i].toLowerCase(), MODE_COLORS[n].toLowerCase(), n));
});

test("world store: switches go to the host, switching on pushes the panel's queries first", () => {
  const timers = fakeTimers();
  const panel = createStore(panelHost(), { timers });
  panel.setCentre("Downtown");
  const host = fakeWorldHost();
  const world = createWorldStore(host, panel, { timers });
  assert.equal(world.getState().enabled, false);
  assert.equal(host.of("setQueries").length, 0, "nothing is pushed while the arcs are off");
  world.setEnabled(true);
  assert.equal(host.calls[0][0], "setQueries", "queries before the switch");
  assert.equal(host.calls[1][0], "setEnabled");
  const [, spider, matrix] = host.of("setQueries")[0];
  assert.equal(JSON.parse(spider).zone, "Downtown");
  assert.equal(JSON.parse(spider).radar, "none");
  assert.equal(JSON.parse(matrix).top, 150);
  assert.equal(world.getState().enabled, true);
  world.setWidthPct(150);
  world.setOpacityPct(5000);
  world.setMarkers(false);
  world.setDrape("projected");
  world.setMode("pairs");
  const st = world.getState();
  assert.equal(st.widthPct, 150);
  assert.equal(st.opacityPct, 100, "clamped");
  assert.equal(st.markers, false);
  assert.equal(st.drape, "projected");
  assert.equal(st.mode, "pairs");
  assert.deepEqual(host.of("setOpacityPct")[0], ["setOpacityPct", 100]);
  assert.deepEqual(host.of("setMode")[0], ["setMode", "pairs"]);
  world.setMode("weird");
  assert.equal(world.getState().mode, "centre");
  world.setEnabled(false);
  assert.deepEqual(host.of("setEnabled").map((c) => c[1]), [true, false]);
});

test("world store: panel filter changes are pushed (debounced, only real changes, only while on)", () => {
  const timers = fakeTimers();
  const panel = createStore(panelHost(), { timers });
  panel.setCentre("Downtown");
  timers.runAll();
  const host = fakeWorldHost();
  const world = createWorldStore(host, panel, { timers });
  panel.setFilter({ classes: ["car"] });
  timers.runAll();
  assert.equal(host.of("setQueries").length, 0, "off: no push");
  world.setEnabled(true);
  const base = host.of("setQueries").length;
  panel.setFilter({ classes: ["car", "bus"] });
  panel.setFilter({ classes: ["bus"] });
  assert.equal(host.of("setQueries").length, base, "debounced");
  timers.runAll();
  assert.equal(host.of("setQueries").length, base + 1, "one push for the burst");
  assert.deepEqual(JSON.parse(host.of("setQueries")[base][1]).class, ["bus"]);
  panel.setView("table"); // a view change alone does not change the queries
  timers.runAll();
  assert.equal(host.of("setQueries").length, base + 1, "identical queries are not pushed again");
  panel.setCentre("Riverside", "spider");
  timers.runAll();
  assert.equal(JSON.parse(host.of("setQueries")[base + 1][1]).zone, "Riverside");
  world.syncNow();
  assert.equal(host.of("setQueries").length, base + 3, "syncNow always pushes");
});

test("world store: the host's values and status flow into the state (the C# side can switch itself off)", () => {
  const timers = fakeTimers();
  const host = fakeWorldHost({ enabled: true, status: JSON.stringify({ state: "ok", message: "3 arcs" }) });
  const world = createWorldStore(host, null, { timers });
  assert.equal(world.getState().enabled, true);
  assert.equal(world.getState().status.state, "ok");
  const seen = [];
  world.subscribe((s) => seen.push(s.enabled));
  host.emit("enabled", false);
  host.emit("status", JSON.stringify({ state: "disabled", message: "switched off after repeated errors" }));
  host.emit("widthPct", 9999);
  assert.equal(world.getState().enabled, false);
  assert.equal(world.getState().status.state, "disabled");
  assert.equal(world.getState().widthPct, 400);
  assert.deepEqual(seen, [false, false, false]);
  host.emit("status", "garbage");
  assert.equal(world.getState().status, null);
});

test("world store restored 'on' after a UI reload tells the game what the panel shows", () => {
  const timers = fakeTimers();
  const panel = createStore(panelHost(), { timers });
  panel.setCentre("Downtown");
  const host = fakeWorldHost({ enabled: true });
  createWorldStore(host, panel, { timers });
  timers.runAll();
  assert.equal(host.of("setQueries").length, 1);
});

test("game host: reads the CS2OdWorld bindings and triggers by name", () => {
  const triggers = [];
  const subs = {};
  const api = {
    bindValue: (group, name, fallback) => {
      assert.equal(group, WORLD_GROUP);
      return { value: fallback, subscribe: (cb) => { subs[name] = cb; return { value: name === "widthPct" ? 150 : undefined, dispose() {} }; } };
    },
    trigger: (group, name, ...args) => triggers.push([group, name, ...args]),
  };
  const host = createWorldGameHost(api);
  assert.equal(WORLD_GROUP, "CS2OdWorld");
  assert.equal(host.initial.widthPct, 150, "the subscription's value wins over the fallback");
  assert.equal(host.initial.enabled, false);
  assert.equal(host.initial.mode, "centre");
  host.setEnabled(true);
  host.setMode("pairs");
  host.setWidthPct(149.6);
  host.setOpacityPct(70);
  host.setMarkers(false);
  host.setDrape("projected");
  host.setQueries("{\"a\":1}", "{\"b\":2}");
  host.resetGuard();
  assert.deepEqual(triggers, [
    [WORLD_GROUP, "SetEnabled", true], [WORLD_GROUP, "SetMode", "pairs"], [WORLD_GROUP, "SetWidthPct", 150], [WORLD_GROUP, "SetOpacityPct", 70],
    [WORLD_GROUP, "SetMarkers", false], [WORLD_GROUP, "SetDrape", "projected"], [WORLD_GROUP, "SetQueries", "{\"a\":1}", "{\"b\":2}"], [WORLD_GROUP, "ResetGuard"],
  ]);
  const got = [];
  host.on("enabled", (v) => got.push(v));
  subs.enabled(true);
  assert.deepEqual(got, [true]);
  // the trigger names match the C# side
  const cs = readFileSync(join(here, "../../src/CS2Od/World/OdWorldUiSystem.cs"), "utf8");
  for (const n of ["SetEnabled", "SetMode", "SetWidthPct", "SetOpacityPct", "SetMarkers", "SetDrape", "SetQueries", "ResetGuard"]) assert.ok(cs.includes('"' + n + '"'), n);
  for (const n of ["enabled", "mode", "widthPct", "opacityPct", "markers", "drape", "status"]) assert.ok(cs.includes('Group, "' + n + '"'), n);
  assert.ok(cs.includes('"CS2OdWorld"'));
});

test("preview host echoes the switches", () => {
  const host = createWorldPreviewHost();
  const world = createWorldStore(host, null);
  world.setEnabled(true);
  assert.equal(world.getState().enabled, true);
  assert.equal(world.getState().status.state, "demo");
  world.setEnabled(false);
  assert.equal(world.getState().status.state, "off");
});

// ------------------------------------------------------------------------------------------------ the rendered tab

let mod;
let ReactDOMServer;
let React;

before(async () => {
  React = require("react");
  ReactDOMServer = require("react-dom/server");
  globalThis.window = globalThis;
  globalThis.React = React;
  const dir = mkdtempSync(join(tmpdir(), "od_world_test_"));
  const out = join(dir, "app.mjs");
  await build({
    entryPoints: [join(here, "../src/ui/App.js")],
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

function loadedPanel(world) {
  const host = panelHost();
  host.initial.source = "real";
  const handlers = {};
  host.on = (ev, fn) => { (handlers[ev] = handlers[ev] || []).push(fn); return () => {}; };
  const timers = { set: () => 1, clear: () => {} };
  const store = createStore(host, { timers });
  store.onOpened();
  const reply = (kind, body) => {
    const last = [...host.log].reverse().find((r) => r.kind === kind);
    (handlers.reply || []).forEach((f) => f({ seq: last.seq, kind, ms: 3, source: "real", body }));
  };
  reply("days", fx("days"));
  reply("matrix", fx("matrix"));
  reply("matrix", fx("matrix"));
  reply("matrix", fx("matrix"));
  if (world) store.world = world;
  store.setView("world");
  return store;
}

test("the World tab renders the switch, the mode, the centre zone and the legend", () => {
  const timers = fakeTimers();
  const store = loadedPanel(null);
  store.world = createWorldStore(fakeWorldHost({ status: JSON.stringify({ state: "ok", message: "9 arcs, 120 segments", fetch_ms: 2, build_ms: 1 }), enabled: true }), store, { timers });
  const Root = mod.createRoot(store, null);
  const html = ReactDOMServer.renderToStaticMarkup(React.createElement(Root, null));
  assert.ok(html.includes(">World<"), "the tab is in the tab list");
  assert.ok(html.includes("Desire lines in the city"));
  assert.ok(html.includes("Hide arcs in the city"), "enabled: the button hides");
  assert.ok(html.includes("9 arcs, 120 segments"));
  assert.ok(html.includes("Centre zone") && html.includes("Direction") && html.includes("Partner zones"));
  assert.ok(html.includes("Line width") && html.includes("Opacity") && html.includes("Drawing style"));
  assert.ok(html.includes("Previous: ") && html.includes("Next: "), "the district buttons");
  assert.ok(html.includes("Ring marker at each zone centre"));
  assert.ok(html.includes("dominant mode"));
});

test("the World tab without a world store (older build) shows a note, never throws", () => {
  const store = loadedPanel(null);
  delete store.world;
  const Root = mod.createRoot(store, null);
  const html = ReactDOMServer.renderToStaticMarkup(React.createElement(Root, null));
  assert.ok(html.includes("not available in this build"));
});

test("sections pushed onto worldSections are rendered in order after the arcs section", async () => {
  const dir = mkdtempSync(join(tmpdir(), "od_world_sections_"));
  const out = join(dir, "sections.mjs");
  await build({
    stdin: {
      contents: `import WorldView, { worldSections, ArcsSection } from ${JSON.stringify(join(here, "../src/ui/WorldView.js").replace(/\\/g, "/"))};
                 import { h } from ${JSON.stringify(join(here, "../src/ui/jsx.js").replace(/\\/g, "/"))};
                 export { WorldView, worldSections, ArcsSection, h };`,
      resolveDir: here,
      loader: "js",
    },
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
  const m = await import(pathToFileURL(out).href);
  assert.equal(m.worldSections[0], m.ArcsSection, "the arcs section is first");
  const Extra = () => m.h("div", null, "ROAD FLOW SECTION");
  m.worldSections.push(Extra);
  const store = loadedPanel(null);
  store.world = createWorldStore(fakeWorldHost(), store, { timers: fakeTimers() });
  const html = ReactDOMServer.renderToStaticMarkup(React.createElement(m.WorldView, { store, st: store.getState() }));
  assert.ok(html.indexOf("Desire lines in the city") >= 0 && html.indexOf("ROAD FLOW SECTION") > html.indexOf("Desire lines in the city"));
});
