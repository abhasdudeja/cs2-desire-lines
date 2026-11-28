// Tests of the first-run notice, the empty state and the "demo city is hidden in the game" behaviour (docs/OPTIONS.md): the notice store with a fake host, the game host's
// bindings and triggers, and the rendered banner / empty state / badges (bundled with esbuild like ui.test.js).
import { test, before } from "node:test";
import assert from "node:assert/strict";
import { readFileSync, mkdtempSync } from "node:fs";
import { fileURLToPath, pathToFileURL } from "node:url";
import { dirname, join } from "node:path";
import { tmpdir } from "node:os";
import { createRequire } from "node:module";
import { build } from "esbuild";

import { createStore } from "../src/lib/store.js";
import { createNoticeStore, noticeFacts, NOTICE_GROUP } from "../src/lib/notice.js";
import { createNoticeGameHost, createNoticePreviewHost } from "../src/host/noticeHost.js";
import { createGameHost } from "../src/host/gameHost.js";

const here = dirname(fileURLToPath(import.meta.url));
const require = createRequire(import.meta.url);
const fx = (name) => JSON.parse(readFileSync(join(here, "fixtures", name + ".json"), "utf8"));

let mod;
let empty;
let ReactDOMServer;
let React;

async function bundle(entry, name) {
  const dir = mkdtempSync(join(tmpdir(), "od_notice_test_"));
  const out = join(dir, name);
  await build({
    entryPoints: [join(here, entry)],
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
  return import(pathToFileURL(out).href);
}

before(async () => {
  React = require("react");
  ReactDOMServer = require("react-dom/server");
  globalThis.window = globalThis;
  globalThis.React = React;
  mod = await bundle("../src/ui/App.js", "app.mjs");
  empty = await bundle("../src/ui/EmptyState.js", "empty.mjs");
});

function fakeNoticeHost(initial = { pending: true, info: JSON.stringify({ enabled: true, interval_min: 20, budget_ms: 2, folder: "D:/data/od" }) }) {
  const handlers = {};
  const calls = [];
  return {
    calls,
    initial,
    dismiss() { calls.push("dismiss"); },
    openOptions() { calls.push("openOptions"); },
    on(ev, fn) { (handlers[ev] = handlers[ev] || []).push(fn); return () => {}; },
    emit(ev, v) { (handlers[ev] || []).forEach((f) => f(v)); },
  };
}

function fakeHost(source) {
  const handlers = {};
  const log = [];
  return {
    log,
    initial: { open: true, source, state: "" },
    request(seq, kind, query) { log.push({ seq, kind, query }); },
    exportFile() {},
    setOpen() {},
    saveState() {},
    setDemo() {},
    on(ev, fn) { (handlers[ev] = handlers[ev] || []).push(fn); return () => {}; },
    reply(kind, body, src) {
      const last = [...log].reverse().find((r) => r.kind === kind);
      (handlers.reply || []).forEach((f) => f({ seq: last.seq, kind, ms: 3, source: src || source, body }));
    },
  };
}

const timers = { set: () => 1, clear: () => {} };
const render = (store) => ReactDOMServer.renderToStaticMarkup(React.createElement(mod.createRoot(store, null), null));

// ------------------------------------------------------------------------------------------------ the notice store
test("noticeFacts quotes the live numbers and survives missing or odd info", () => {
  assert.deepEqual(noticeFacts({ enabled: true, interval_min: 30, budget_ms: 1.5, folder: "x" }), { enabled: true, interval: 30, budget: 1.5, folder: "x" });
  assert.deepEqual(noticeFacts(null), { enabled: true, interval: 20, budget: 2, folder: "" });
  assert.deepEqual(noticeFacts({ enabled: false, interval_min: "x", budget_ms: -1 }), { enabled: false, interval: 20, budget: 2, folder: "" });
});

test("notice store: pending from the host, dismiss goes to the game and hides the banner at once", () => {
  const host = fakeNoticeHost();
  const store = createNoticeStore(host);
  assert.equal(store.getState().pending, true);
  assert.equal(store.getState().info.interval_min, 20);
  const seen = [];
  store.subscribe((s) => seen.push(s.pending));
  store.dismiss();
  assert.equal(store.getState().pending, false);
  assert.deepEqual(host.calls, ["dismiss"]);
  assert.deepEqual(seen, [false]);
  store.openOptions();
  assert.deepEqual(host.calls, ["dismiss", "openOptions"]);
  // the game says "pending" again (the options page's "show the notice again")
  host.emit("pending", true);
  assert.equal(store.getState().pending, true);
  host.emit("info", JSON.stringify({ enabled: false, interval_min: 45, budget_ms: 1, folder: "" }));
  assert.equal(store.getState().info.interval_min, 45);
  host.emit("info", "not json");
  assert.equal(store.getState().info, null);
});

test("notice game host binds the CS2OdNotice group and calls its two triggers", () => {
  const bound = {};
  const calls = [];
  const api = {
    bindValue(group, name, fallback) {
      assert.equal(group, NOTICE_GROUP);
      assert.equal(NOTICE_GROUP, "CS2OdNotice");
      const b = { value: fallback, listeners: [], subscribe(fn) { this.listeners.push(fn); return { value: this.value, dispose() {} }; } };
      bound[name] = b;
      return b;
    },
    trigger(...args) { calls.push(args); },
  };
  const host = createNoticeGameHost(api);
  assert.ok(bound.pending && bound.info);
  assert.equal(host.initial.pending, false);
  const got = [];
  host.on("pending", (v) => got.push(v));
  bound.pending.listeners.forEach((f) => f(true));
  assert.deepEqual(got, [true]);
  host.dismiss();
  host.openOptions();
  assert.deepEqual(calls, [[NOTICE_GROUP, "Dismiss"], [NOTICE_GROUP, "OpenOptions"]]);
});

test("notice preview host: pending until dismissed, ?notice=0 starts dismissed", () => {
  const host = createNoticePreviewHost(true);
  const store = createNoticeStore(host);
  assert.equal(store.getState().pending, true);
  store.dismiss();
  assert.equal(store.getState().pending, false);
  assert.equal(createNoticePreviewHost(false).initial.pending, false);
});

// ------------------------------------------------------------------------------------------------ rendering
function loaded(source, daysBody) {
  const host = fakeHost(source);
  const store = createStore(host, { timers });
  store.onOpened();
  host.reply("days", daysBody);
  host.reply("matrix", fx("matrix"));
  host.reply("matrix", fx("matrix"));
  host.reply("matrix", fx("matrix"));
  return { store, host };
}

test("the banner says what is recorded, where it is stored, the cost and how to turn it off; dismissing removes it", () => {
  const { store } = loaded("real", fx("days"));
  const host = fakeNoticeHost();
  store.notice = createNoticeStore(host);
  const html = render(store);
  assert.ok(html.includes("Welcome to Desire Lines"));
  assert.ok(html.includes("Every 20 game minutes"));
  assert.ok(html.includes("on this PC") && html.includes("D:/data/od"));
  assert.ok(html.includes("Nothing leaves your computer") && html.includes("nothing is written into your save"));
  assert.ok(html.includes("about 2 ms per simulation tick"));
  assert.ok(html.includes("Options, Mods, Desire Lines"));
  assert.ok(html.includes("Got it") && html.includes("Turn recording off") && html.includes("Open the options"));
  store.notice.dismiss();
  assert.ok(!render(store).includes("Welcome to Desire Lines"));
});

test("the banner with the recorder switched off does not claim it is recording and offers no 'turn off'", () => {
  const { store } = loaded("real", fx("days"));
  store.notice = createNoticeStore(fakeNoticeHost({ pending: true, info: JSON.stringify({ enabled: false, interval_min: 20, budget_ms: 2, folder: "" }) }));
  const html = render(store);
  assert.ok(html.includes("switched off at the moment"));
  assert.ok(!html.includes("Turn recording off"));
});

test("no banner without a notice store (older build) or when nothing is pending", () => {
  const { store } = loaded("real", fx("days"));
  assert.ok(!render(store).includes("Welcome to Desire Lines"));
  store.notice = createNoticeStore(fakeNoticeHost({ pending: false, info: "" }));
  assert.ok(!render(store).includes("Welcome to Desire Lines"));
});

test("real source without any recorded day: the empty state, not tables and not the demo city", () => {
  const { store } = loaded("real", { days: [], current_day: 3, slice_labels: [] });
  const html = render(store);
  assert.ok(html.includes("No trips recorded yet"), "empty state");
  assert.ok(html.includes("Open the Recorder tab"));
  assert.ok(!html.includes("DEMO DATA") && html.includes("RECORDED"), "no demo badge in normal use");
  assert.ok(!html.includes("Downtown"), "no demo data");
});

test("the recorder tab stays usable in the empty state", () => {
  const { store, host } = loaded("real", { days: [], current_day: 3, slice_labels: [] });
  store.setView("recorder");
  host.reply("status", fx("status"), "real");
  const html = render(store);
  assert.ok(!html.includes("No trips recorded yet"));
  assert.ok(html.includes("Recorded days") && (html.includes("Switch recording OFF") || html.includes("Switch recording ON")));
  assert.ok(!html.includes("Show demo data"), "no demo button in normal use");
  assert.ok(html.includes("Recording is ON by default"));
});

test("real source while the OD module is not running: a warning, not a stack of errors", () => {
  const host = fakeHost("real");
  const store = createStore(host, { timers });
  store.onOpened();
  host.reply("days", { error: "the OD module is not running (no city is loaded yet)", kind: "unavailable" });
  const html = render(store);
  assert.ok(html.includes("No recorded data yet"));
  assert.ok(html.includes("not running"));
  assert.ok(!html.includes("DEMO DATA"));
});

test("emptyReason: only for the real source, only when the days are read and none exist", () => {
  const { emptyReason } = empty;
  assert.equal(emptyReason(null), null);
  assert.equal(emptyReason({ source: "synthetic", days: { body: { days: [] } } }), null, "the preview keeps its demo city");
  assert.equal(emptyReason({ source: "real", days: { body: null, error: null } }), null, "not read yet");
  assert.equal(emptyReason({ source: "real", days: { body: { days: [{ day: 1 }] } } }), null);
  assert.equal(emptyReason({ source: "real", days: { body: { days: [] } } }).kind, "none");
  assert.equal(emptyReason({ source: "real", days: { body: null, error: "x" } }).kind, "unavailable");
});

test("the demo badge only appears for the synthetic source (the preview and the hidden option)", () => {
  const { store } = loaded("synthetic", fx("days"));
  assert.ok(render(store).includes("DEMO DATA"));
});

test("the game host starts on the real source (the demo is never the default in the game)", () => {
  const api = {
    bindValue(group, name, fallback) {
      return { value: fallback, subscribe() { return { value: undefined, dispose() {} }; } };
    },
    trigger() {},
  };
  assert.equal(createGameHost(api).initial.source, "real");
});
