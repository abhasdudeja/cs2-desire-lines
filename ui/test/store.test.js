// The store against a fake host that answers from the real fixtures: request ordering, stale answers, errors, persistence, exports.
import { test } from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { fileURLToPath } from "node:url";
import { dirname, join } from "node:path";

import { createStore } from "../src/lib/store.js";
import { selectTable, selectCompare, selectSpider, buildExport } from "../src/lib/views.js";
import { parseCsv } from "../src/lib/csv.js";

const here = dirname(fileURLToPath(import.meta.url));
const fx = (name) => JSON.parse(readFileSync(join(here, "fixtures", name + ".json"), "utf8"));

// a manual timer queue so debounce and timeouts are deterministic
function fakeTimers() {
  let id = 0;
  const tasks = new Map();
  return {
    set: (f, ms) => { tasks.set(++id, { f, ms }); return id; },
    clear: (t) => tasks.delete(t),
    // runAll fires the short timers (debounce, persist); runTimeouts fires the long watchdogs
    runAll() { const list = [...tasks.entries()].filter(([, t]) => t.ms < 5000); for (const [k] of list) tasks.delete(k); for (const [, t] of list) t.f(); },
    runTimeouts() { const list = [...tasks.entries()].filter(([, t]) => t.ms >= 5000); for (const [k] of list) tasks.delete(k); for (const [, t] of list) t.f(); },
    count: () => tasks.size,
  };
}

function fakeHost(initial = {}) {
  const handlers = {};
  const log = { requests: [], exports: [], open: [], saved: [], demo: [] };
  return {
    log,
    initial: { open: false, source: "synthetic", state: "", ...initial },
    request(seq, kind, query) { log.requests.push({ seq, kind, query }); },
    exportFile(seq, kind, stem, content) { log.exports.push({ seq, kind, stem, content }); },
    setOpen(o) { log.open.push(o); },
    saveState(t) { log.saved.push(t); },
    setDemo(d) { log.demo.push(d); },
    on(ev, fn) { (handlers[ev] = handlers[ev] || []).push(fn); return () => {}; },
    emit(ev, v) { for (const f of handlers[ev] || []) f(v); },
    reply(kind, body, extra = {}) {
      const last = [...log.requests].reverse().find((r) => r.kind === kind);
      handlers.reply.forEach((f) => f({ seq: last.seq, kind, ms: 1.5, source: "synthetic", body, ...extra }));
    },
    lastRequest: (kind) => [...log.requests].reverse().find((r) => r.kind === kind),
  };
}

function setup(initial) {
  const timers = fakeTimers();
  const host = fakeHost(initial);
  const store = createStore(host, { timers });
  return { host, store, timers };
}

test("opening loads days, then the zone catalog, then the table", () => {
  const { host, store } = setup();
  store.setOpen(true);
  assert.deepEqual(host.log.open, [true]);
  assert.equal(host.log.requests.length, 1);
  assert.equal(host.log.requests[0].kind, "days");
  host.reply("days", fx("days"));
  // the days answer triggers the catalog read (day=all, top=1)
  const cat = host.lastRequest("matrix");
  assert.equal(cat.query.day, "all");
  assert.equal(cat.query.top, 1);
  assert.deepEqual([store.getState().filter.cmpA.from, store.getState().filter.cmpB.from], [21, 22], "compare defaults to the two latest closed days (23 is open)");
  host.reply("matrix", fx("matrix"));
  const st = store.getState();
  assert.ok(st.catalog.loaded && st.catalog.zones.length >= 10);
  assert.ok(st.filter.centre, "a centre zone was chosen");
  // the active view (table) is requested next
  const table = host.log.requests.filter((r) => r.kind === "matrix");
  assert.equal(table.length, 2);
  assert.equal(table[1].query.day, "latest");
  host.reply("matrix", fx("matrix"));
  assert.ok(selectTable(store.getState()).count > 10);
});

test("filter changes are debounced into one read and persisted", () => {
  const { host, store, timers } = setup();
  store.setOpen(true);
  host.reply("days", fx("days"));
  host.reply("matrix", fx("matrix")); // catalog
  host.reply("matrix", fx("matrix")); // table
  host.reply("matrix", fx("matrix")); // line names
  const before = host.log.requests.length;
  store.setFilter({ minTrips: 1 });
  store.setFilter({ minTrips: 12 });
  store.setFilter({ oTypes: ["res_high"], dTypes: ["commercial"] });
  assert.equal(host.log.requests.length, before, "nothing is sent while typing");
  timers.runAll();
  const reqs = host.log.requests.slice(before);
  const m = reqs.filter((r) => r.kind === "matrix");
  assert.equal(m.length, 1);
  assert.equal(m[0].query.min, 12);
  assert.deepEqual(m[0].query.o_type, ["res_high"]);
  assert.deepEqual(m[0].query.d_type, ["commercial"]);
  assert.ok(host.log.saved.length >= 1);
  const saved = JSON.parse(host.log.saved[host.log.saved.length - 1]);
  assert.deepEqual(saved.filter.oTypes, ["res_high"]);
});

test("a second request of the same kind waits for the first and the newest wins; stale answers are dropped", () => {
  const { host, store, timers } = setup({ state: JSON.stringify({ filter: { view: "table", centre: "Downtown" } }) });
  store.refresh();
  assert.equal(host.log.requests.length, 1);
  const first = host.log.requests[0];
  store.setFilter({ minTrips: 3 });
  timers.runAll();
  store.setFilter({ minTrips: 4 });
  timers.runAll();
  assert.equal(host.log.requests.length, 1, "still waiting for the first answer");
  // an answer with a foreign seq changes nothing
  host.emit("reply", { seq: 999, kind: "matrix", body: fx("matrix") });
  assert.equal(store.getState().matrix.body, null);
  host.emit("reply", { seq: first.seq, kind: "matrix", ms: 2, source: "synthetic", body: fx("matrix") });
  assert.equal(host.log.requests.length, 2, "the queued request went out after the answer");
  assert.equal(host.log.requests[1].query.min, 4);
});

test("an error body becomes a message, not a crash; a timeout frees the lane", () => {
  const { host, store, timers } = setup();
  store.refresh();
  host.reply("matrix", fx("error"));
  const st = store.getState();
  assert.ok(st.matrix.error && st.matrix.error.includes("day must be"));
  assert.equal(st.matrix.body, null);
  store.refresh();
  assert.equal(store.getState().matrix.loading, true);
  timers.runTimeouts(); // the timeout fires
  assert.ok(/no answer/.test(store.getState().matrix.error));
  assert.equal(store.getState().matrix.loading, false);
  store.refresh();
  assert.equal(host.log.requests.length, 3);
});

test("spider view requests the centre zone; unknown zone is found=false", () => {
  const { host, store } = setup({ state: JSON.stringify({ filter: { view: "spider", centre: "Downtown", direction: "out", topN: 6 } }) });
  store.refresh();
  const r = host.lastRequest("spider");
  assert.equal(r.query.zone, "Downtown");
  assert.equal(r.query.direction, "out");
  assert.equal(r.query.top_n, 6);
  host.reply("spider", fx("spider"));
  const sp = selectSpider(store.getState());
  assert.ok(sp.partners.length >= 5 && sp.axes.length >= 5);
  store.setCentre("Nowhere");
  host.reply("spider", fx("spider_unknown"));
  assert.equal(selectSpider(store.getState()).partners.length, 0);
});

test("compare view and the diverging lists", () => {
  const { host, store } = setup({ state: JSON.stringify({ filter: { view: "compare", cmpA: { from: 21 }, cmpB: { from: 22 } } }) });
  store.refresh();
  const r = host.lastRequest("compare");
  assert.equal(r.query.day_a, "21");
  assert.equal(r.query.day_b, "22");
  host.reply("compare", fx("compare"));
  const c = selectCompare(store.getState());
  assert.ok(c.gains.length > 0);
  store.setSort("compare", "delta_pct");
  assert.equal(store.getState().sort.compare.col, "delta_pct");
});

test("sorting toggles the direction and text columns start ascending", () => {
  const { store } = setup();
  store.setSort("table", "origin");
  assert.deepEqual(store.getState().sort.table, { col: "origin", dir: "asc" });
  store.setSort("table", "origin");
  assert.deepEqual(store.getState().sort.table, { col: "origin", dir: "desc" });
  store.setSort("table", "value");
  assert.deepEqual(store.getState().sort.table, { col: "value", dir: "desc" });
});

test("exports: CSV of the table has a header, one line per row and the mode columns; the answer lands in lastExport", () => {
  const { host, store } = setup();
  store.refresh();
  host.reply("matrix", fx("matrix"));
  const ex = buildExport("table", store.getState());
  assert.ok(ex && ex.rows > 10);
  const rows = parseCsv(ex.csv);
  assert.equal(rows.length, ex.rows + 1);
  assert.deepEqual(rows[0].slice(0, 2), ["origin", "destination"]);
  assert.ok(rows[0].includes("mode_car"));
  const j = JSON.parse(ex.json);
  assert.equal(j.view, "table");
  assert.ok(Array.isArray(j.body.rows));
  const seq = store.exportFile("csv", ex.stem, ex.csv);
  assert.equal(host.log.exports[0].kind, "csv");
  host.emit("export", { seq, kind: "export", body: { ok: true, kind: "csv", path: "C:\\x\\a.csv", bytes: 10 } });
  assert.equal(store.getState().lastExport.path, "C:\\x\\a.csv");
  assert.equal(store.getState().exports.length, 1);
  host.emit("export", { seq: 5, kind: "export", body: { ok: false, error: "disk full" } });
  assert.equal(store.getState().lastExport.error, "disk full");
});

test("with no data every export is null and the table is empty", () => {
  const { store } = setup();
  assert.equal(buildExport("table", store.getState()), null);
  assert.equal(buildExport("spider", store.getState()), null);
  assert.equal(buildExport("compare", store.getState()), null);
  assert.equal(selectTable(store.getState()).count, 0);
});

test("restored state is sanitised; a broken saved state falls back to defaults", () => {
  const a = setup({ state: "{not json" });
  assert.equal(a.store.getState().filter.view, "table");
  const b = setup({ state: JSON.stringify({ filter: { direction: "bogus", topN: -4, origins: ["Downtown", 7] } }) });
  assert.equal(b.store.getState().filter.direction, "both");
  assert.deepEqual(b.store.getState().filter.origins, ["Downtown"]);
});

test("a source change resets the data and reloads while open", () => {
  const { host, store } = setup();
  store.setOpen(true);
  host.reply("days", fx("days"));
  assert.ok(store.getState().days.body);
  host.emit("source", "real");
  assert.equal(store.getState().source, "real");
  assert.equal(store.getState().days.body, null);
  assert.equal(host.lastRequest("days").seq > 1, true);
});

test("the hotkey path: the host reports open and the store loads", () => {
  const { host, store } = setup();
  host.emit("open", true);
  assert.equal(store.getState().open, true);
  assert.equal(host.lastRequest("days").kind, "days");
});

test("a different loaded city drops what the panel holds and reads again", () => {
  const { host, store } = setup({ open: true, source: "real", state: "", city: "aaa:1" });
  store.setOpen(true);
  host.reply("days", fx("days"));
  assert.ok(store.getState().days.body);
  const before = host.log.requests.filter((r) => r.kind === "days").length;
  host.emit("city", "aaa:1");
  assert.equal(host.log.requests.filter((r) => r.kind === "days").length, before, "the same city changes nothing");
  assert.ok(store.getState().days.body);
  host.emit("city", "bbb:1");
  assert.equal(store.getState().days.body, null, "the old city's days are dropped");
  assert.equal(host.log.requests.filter((r) => r.kind === "days").length, before + 1, "and read again, the panel being open");
  host.emit("city", "bbb:2");
  assert.equal(host.log.requests.filter((r) => r.kind === "days").length, before + 1, "a second change while the first read is in flight queues no extra read");
});

test("one district in the either-end filter is the centre, and moves with it", () => {
  const { store } = setup();
  store.setFilter({ anyZones: ["Downtown"] });
  assert.equal(store.getState().filter.centre, "Downtown");
  store.setCentre("Westside");
  assert.deepEqual(store.getState().filter.anyZones, ["Westside"]);
  store.setFilter({ anyZones: ["Westside", "Downtown"] });
  store.setCentre("Harbor East");
  assert.deepEqual(store.getState().filter.anyZones, ["Westside", "Downtown"], "several districts stay as chosen");
  store.setFilter({ anyZones: [] });
  store.setCentre("Downtown");
  assert.deepEqual(store.getState().filter.anyZones, [], "no filter: only the centre moves");
  assert.equal(store.getState().filter.centre, "Downtown");
});
