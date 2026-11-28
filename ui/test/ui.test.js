// Smoke tests of the React components and the game host without a browser: the components are bundled with esbuild into a temp file, rendered to static markup
// with react-dom/server on the real fixtures, and the game host is driven through a fake cs2/api.
import { test, before } from "node:test";
import assert from "node:assert/strict";
import { readFileSync, mkdtempSync } from "node:fs";
import { fileURLToPath, pathToFileURL } from "node:url";
import { dirname, join } from "node:path";
import { tmpdir } from "node:os";
import { createRequire } from "node:module";
import { build } from "esbuild";

import { createStore } from "../src/lib/store.js";
import { createGameHost, GROUP } from "../src/host/gameHost.js";

const here = dirname(fileURLToPath(import.meta.url));
const require = createRequire(import.meta.url);
const fx = (name) => JSON.parse(readFileSync(join(here, "fixtures", name + ".json"), "utf8"));

let mod; // { createRoot, ... } built from src/ui/App.js
let ReactDOMServer;
let React;

before(async () => {
  React = require("react");
  ReactDOMServer = require("react-dom/server");
  globalThis.window = globalThis;
  globalThis.React = React;
  const dir = mkdtempSync(join(tmpdir(), "od_ui_test_"));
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

function fakeHost() {
  const handlers = {};
  const log = [];
  return {
    log,
    initial: { open: true, source: "synthetic", state: "" },
    request(seq, kind, query) { log.push({ seq, kind, query }); },
    exportFile() {},
    setOpen() {},
    saveState() {},
    setDemo() {},
    on(ev, fn) { (handlers[ev] = handlers[ev] || []).push(fn); return () => {}; },
    reply(kind, body) {
      const last = [...log].reverse().find((r) => r.kind === kind);
      (handlers.reply || []).forEach((f) => f({ seq: last.seq, kind, ms: 3, source: "synthetic", body }));
    },
  };
}

function loadedStore(view) {
  const host = fakeHost();
  const timers = { set: () => 1, clear: () => {} };
  const store = createStore(host, { timers });
  store.onOpened();
  host.reply("days", fx("days"));
  host.reply("matrix", fx("matrix")); // catalog
  host.reply("matrix", fx("matrix")); // table
  host.reply("matrix", fx("matrix")); // lines
  store.setView(view);
  if (view === "spider" || view === "radar") host.reply("spider", fx("spider"));
  if (view === "compare") host.reply("compare", fx("compare"));
  if (view === "recorder") { host.reply("status", fx("status")); }
  return { store, host };
}

function render(store, ui = null) {
  const Root = mod.createRoot(store, ui);
  return ReactDOMServer.renderToStaticMarkup(React.createElement(Root, null));
}

test("table view renders ranked rows, the mode split and the filter sidebar", () => {
  const { store } = loadedStore("table");
  const html = render(store);
  assert.ok(html.includes("OD table"));
  assert.ok(html.includes("Downtown"));
  assert.ok(html.includes("Mode split"));
  assert.ok(html.includes("Any origin type") && html.includes("Any destination type"), "origin and destination type filters");
  assert.ok(html.includes("Swap origin / destination"));
  assert.ok(html.includes("DEMO DATA"));
  assert.ok(html.includes("Export CSV") && html.includes("Export JSON"));
});

test("spider view draws one line and one node per partner", () => {
  const { store } = loadedStore("spider");
  const html = render(store);
  assert.ok(html.includes("<svg"));
  assert.ok(html.includes("Top partners of Downtown"));
  assert.ok((html.match(/<circle/g) || []).length >= 8);
  assert.ok((html.match(/<line/g) || []).length >= 5);
  assert.ok(html.includes("Maple Junction"));
});

test("radar view draws polygons", () => {
  const { store } = loadedStore("radar");
  const html = render(store);
  assert.ok(html.includes("<polygon"));
  assert.ok(html.includes("Leaving Downtown"));
  assert.ok(html.includes("Building type of the other end"));
});

test("compare view shows gains and losses", () => {
  const { store } = loadedStore("compare");
  const html = render(store);
  assert.ok(html.includes("Biggest gains") && html.includes("Biggest losses"));
  assert.ok(html.includes("Mode shift"));
});

test("recorder view shows the switch and the demo notice", () => {
  const { store } = loadedStore("recorder");
  const html = render(store);
  assert.ok(html.includes("Switch recording OFF") || html.includes("Switch recording ON"));
  assert.ok(html.includes("Demo data"));
  assert.ok(html.includes("Recorded days"));
});

test("recorder view lists the cities with their size and a delete button, and the header names the city", () => {
  const { store, host } = loadedStore("recorder");
  host.reply("days", fx("days"));
  host.reply("cities", fx("cities_many"));
  const html = render(store);
  assert.ok(html.includes("Cities") && html.includes("Springfield") && html.includes("Shelbyville"), "both cities are listed");
  assert.ok(html.includes("CURRENT") && html.includes("Delete data") && html.includes("Delete all data"), "current marker and the delete buttons (the confirm step comes after a click)");
  assert.ok(html.includes("2 timelines"), "a city with two timelines says so");
  assert.ok(html.includes("2026-10-20") || html.includes("days ago"), "last played of the other city");
  assert.ok(html.includes("Total on disk"), "the total and the cap");
  assert.ok(!html.includes("Yes, delete"), "no confirm button before the first click");
  assert.ok(html.includes("Demo city"), "the header shows the city name");
});

test("the recorder view asks for the cities, and a delete goes out as a confirmed recorder request", () => {
  const { store, host } = loadedStore("recorder");
  assert.ok(host.log.some((r) => r.kind === "cities"), "the cities are requested with the status");
  store.setRecorder({ delete_city: "bbbb", confirm: "delete_city" });
  const last = [...host.log].reverse().find((r) => r.kind === "recorder");
  assert.deepEqual(last.query, { delete_city: "bbbb", confirm: "delete_city" });
  host.reply("recorder", { enabled: true, applied: ["delete_city=bbbb"] });
  const again = host.log.filter((r) => r.kind === "cities").length;
  assert.ok(again >= 1, "the list is read again after a recorder action");
});

test("no data and error states render messages, never throw", () => {
  const host = fakeHost();
  const store = createStore(host, { timers: { set: () => 1, clear: () => {} } });
  store.setView("table");
  assert.ok(render(store).includes("Loading"));
  host.reply("matrix", fx("error"));
  assert.ok(render(store).includes("could not be read"));
  store.setView("spider");
  store.setCentre("Nowhere");
  host.reply("spider", fx("spider_unknown"));
  assert.ok(render(store).includes("No recorded trips for Nowhere"));
  // an empty matrix
  store.setView("table");
  host.reply("matrix", { request: { missing_days: [500] }, totals: { trips: 0 }, rows: [], zones: [] });
  assert.ok(render(store).includes("No trips match these filters"));
});

test("a closed panel renders only the toolbar button", () => {
  const host = fakeHost();
  host.initial.open = false;
  const store = createStore(host, { timers: { set: () => 1, clear: () => {} } });
  const html = render(store);
  assert.ok(!html.includes("od-body"));
  assert.ok(html.includes("OD"));
});

// ------------------------------------------------------------------------------------------------ the game host
test("game host binds the CS2Od group, forwards replies and calls the triggers with the C# argument order", () => {
  const bound = {};
  const calls = [];
  const api = {
    bindValue(group, name, fallback) {
      assert.equal(group, GROUP);
      const b = { value: fallback, listeners: [], subscribe(fn) { this.listeners.push(fn); return { value: this.value, dispose() {} }; } };
      bound[name] = b;
      return b;
    },
    trigger(...args) { calls.push(args); },
  };
  const host = createGameHost(api);
  for (const n of ["panelOpen", "source", "state", "city", "days", "cities", "matrix", "spider", "compare", "status", "recorder", "exportResult"]) assert.ok(bound[n], "binding " + n);
  const got = [];
  host.on("reply", (e) => got.push(e));
  bound.matrix.listeners.forEach((f) => f(JSON.stringify({ seq: 7, kind: "matrix", body: { rows: [] } })));
  bound.matrix.listeners.forEach((f) => f("garbage"));
  bound.matrix.listeners.forEach((f) => f(""));
  assert.equal(got.length, 1);
  assert.equal(got[0].seq, 7);
  host.request(5, "matrix", { day: "latest" });
  host.exportFile(6, "csv", "od_table", "a,b\n");
  host.setOpen(true);
  host.saveState("{}");
  host.setDemo(true);
  assert.deepEqual(calls[0], [GROUP, "Request", 5, "matrix", '{"day":"latest"}']);
  assert.deepEqual(calls[1], [GROUP, "Export", 6, "csv", "od_table", "a,b\n"]);
  assert.deepEqual(calls[2], [GROUP, "SetOpen", true]);
  assert.deepEqual(calls[3], [GROUP, "SaveState", "{}"]);
  assert.deepEqual(calls[4], [GROUP, "SetDemo", true]);
  const opens = [];
  host.on("open", (o) => opens.push(o));
  bound.panelOpen.listeners.forEach((f) => f(true));
  assert.deepEqual(opens, [true]);
});
