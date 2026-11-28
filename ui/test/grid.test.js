// The Grid view (small multiples of the spider): the data model, the shared layout, the store read and the export rows. Pure; the render test is in ui.test.js.
import { test } from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { fileURLToPath } from "node:url";
import { dirname, join } from "node:path";

import { buildGrid, gridExportRows } from "../src/lib/gridModel.js";
import { createGridLayout } from "../src/lib/gridLayout.js";
import { createStore } from "../src/lib/store.js";
import { VIEWS } from "../src/lib/filters.js";

const here = dirname(fileURLToPath(import.meta.url));
const fx = (name) => JSON.parse(readFileSync(join(here, "fixtures", name + ".json"), "utf8"));

// A -> B 100 (60 car, 40 walk), B -> A 30 walk, A -> C 10, C -> C 50 (inside), outside -> A 20, ? -> A 7 (unknown start)
const body = {
  zones: [
    { zone: "A", kind: "district", x: 0, z: 0 },
    { zone: "B", kind: "district", x: 1000, z: 0 },
    { zone: "C", kind: "district", x: 0, z: -1000 },
    { zone: "outside", kind: "outside", x: null, z: null },
  ],
  rows: [
    { origin: "A", destination: "B", class: "car", value: 60 },
    { origin: "A", destination: "B", class: "pedestrian", value: 40 },
    { origin: "B", destination: "A", class: "pedestrian", value: 30 },
    { origin: "A", destination: "C", class: "bus", value: 10 },
    { origin: "C", destination: "C", class: "pedestrian", value: 50 },
    { origin: "outside", destination: "A", class: "car", value: 20 },
    { origin: "?", destination: "A", class: "pedestrian", value: 7 },
  ],
  truncated: false,
};

test("the model has one cell per zone with trips, busiest first, unknown ends left out", () => {
  const m = buildGrid(body, { direction: "both" });
  assert.deepEqual(m.cells.map((c) => c.zone), ["A", "B", "outside", "C"]); // A: 100+10 out, 30+20 in = 160; B 130; outside 20; C 10 (its 50 inside trips are not between zones)
  assert.equal(m.unknownTrips, 7);
  assert.equal(m.total, 100 + 30 + 10 + 50 + 20);
  const a = m.cells[0];
  assert.equal(a.total, 160);
  assert.equal(a.partners[0].zone, "B");
  assert.equal(a.partners[0].value, 130);
  assert.equal(a.partners[0].dominant, "pedestrian"); // walking 40 + 30 = 70 beats car 60
  assert.deepEqual(a.partners.map((p) => p.zone), ["B", "outside", "C"]);
});

test("direction picks the values: out, in, both", () => {
  const out = buildGrid(body, { direction: "out" });
  const a = out.cells.find((c) => c.zone === "A");
  assert.equal(a.total, 110);
  assert.deepEqual(a.partners.map((p) => [p.zone, p.value]), [["B", 100], ["C", 10]]);
  const inn = buildGrid(body, { direction: "in" });
  const a2 = inn.cells.find((c) => c.zone === "A");
  assert.equal(a2.total, 50);
  assert.deepEqual(a2.partners.map((p) => [p.zone, p.value]), [["outside", 20], ["B", 30]].sort((x, y) => y[1] - x[1]));
});

test("a zone that only has trips inside itself still gets a cell, with its self share", () => {
  const m = buildGrid({ zones: [{ zone: "Z", x: 0, z: 0 }], rows: [{ origin: "Z", destination: "Z", class: "pedestrian", value: 9 }] }, {});
  assert.equal(m.cells.length, 1);
  assert.equal(m.cells[0].internal, 9);
  assert.equal(m.cells[0].selfShare, 1);
  assert.equal(m.cells[0].partners.length, 0);
});

test("self containment: inside trips over inside plus leaving trips", () => {
  const c = buildGrid(body, { direction: "out" }).cells.find((x) => x.zone === "C");
  assert.equal(c.internal, 50);
  assert.ok(Math.abs(c.selfShare - 50 / 50) < 1e-9, "C has no leaving trips, everything stays inside");
  const a = buildGrid(body, { direction: "out" }).cells.find((x) => x.zone === "A");
  assert.equal(a.selfShare, 0);
});

test("sort by name, lines per zone and the rest of the partners", () => {
  const byName = buildGrid(body, { sort: "name" });
  assert.deepEqual(byName.cells.map((c) => c.zone), ["A", "B", "C", "outside"]);
  const one = buildGrid(body, { direction: "both", partners: 1 }).cells[0];
  assert.equal(one.partners.length, 1);
  assert.equal(one.partnerCount, 3);
  assert.equal(one.others, 30);
  assert.equal(buildGrid(body, { partners: 0 }).cells[0].partners.length, 3, "0 keeps all partners (the export)");
});

test("one width scale for every cell: the biggest partner value of the whole city", () => {
  const m = buildGrid(body, { direction: "both" });
  assert.equal(m.maxEdge, 130);
  const lay = createGridLayout(m, { width: 200, height: 120 });
  const wOf = (zone, partner) => lay.layoutCell(m.cells.find((c) => c.zone === zone)).edges.find((e) => e.zone === partner).width;
  assert.ok(wOf("A", "B") > wOf("C", "A"), "the 130 trip line is wider than the 10 trip line");
  assert.equal(wOf("A", "B"), wOf("B", "A"), "the same pair has the same width in both cells");
});

test("every cell uses the same map positions", () => {
  const m = buildGrid(body, {});
  const lay = createGridLayout(m, { width: 200, height: 120 });
  const a = lay.layoutCell(m.cells.find((c) => c.zone === "A"));
  const b = lay.layoutCell(m.cells.find((c) => c.zone === "B"));
  const posOf = (cell, zone) => cell.dots.find((d) => d.zone === zone);
  assert.deepEqual({ x: posOf(a, "B").x, y: posOf(a, "B").y }, lay.project(1000, 0), "B is a dot at its map position in A's cell");
  assert.deepEqual({ x: b.ring.x, y: b.ring.y }, lay.project(1000, 0), "and the ring of B's cell is at the same place");
});

test("zones without a map position sit on the dock at the right edge", () => {
  const m = buildGrid(body, {});
  assert.equal(m.hasOffMap, true);
  const lay = createGridLayout(m, { width: 200, height: 120 });
  assert.equal(lay.hasDock, true);
  const a = lay.layoutCell(m.cells.find((c) => c.zone === "A"));
  const out = a.dots.find((d) => d.zone === "outside");
  assert.equal(out.offMap, true);
  assert.equal(out.x, lay.dockX);
  const cell = lay.layoutCell(m.cells.find((c) => c.zone === "outside"));
  assert.equal(cell.ring.x, lay.dockX, "the cell of an off-map zone has its ring on the dock");
  // everything stays inside the box
  for (const d of [...a.dots, ...cell.dots]) assert.ok(d.x >= 0 && d.x <= 200 && d.y >= 0 && d.y <= 120, JSON.stringify(d));
});

test("labels: the biggest partners only, none above the limit, inside the box", () => {
  const m = buildGrid(body, {});
  const lay = createGridLayout(m, { width: 200, height: 120, maxLabels: 2 });
  const a = lay.layoutCell(m.cells[0]);
  assert.equal(a.labels.length, 2);
  assert.deepEqual(a.labels.map((l) => l.zone), ["B", "outside"]);
});

test("a city without positions or without trips gives an empty model, never throws", () => {
  for (const b of [null, {}, { rows: [] }, { rows: [{ origin: "X", destination: "Y", value: 3 }] }]) {
    const m = buildGrid(b, {});
    const lay = createGridLayout(m, {});
    for (const c of m.cells) lay.layoutCell(c);
  }
  assert.equal(buildGrid(null, {}).cells.length, 0);
  const m = buildGrid({ rows: [{ origin: "X", destination: "Y", value: 3 }] }, {});
  assert.equal(m.cells.length, 2);
  assert.equal(m.hasOffMap, true);
});

test("the export has one row per zone and partner, all partners", () => {
  const rows = gridExportRows(body, "both");
  assert.equal(rows.length, 3 + 1 + 1 + 1); // A: B, outside, C; B: A; C: A; outside: A
  assert.ok(rows.every((r) => r.zone && r.partner && r.value > 0));
});

test("the grid read: the store asks the matrix with every row, and the view is a known view", () => {
  assert.ok(VIEWS.includes("grid"));
  const log = [];
  const handlers = {};
  const host = {
    initial: { open: true, source: "synthetic", state: JSON.stringify({ filter: { view: "grid" } }) },
    request(seq, kind, query) { log.push({ seq, kind, query }); },
    exportFile() {}, setOpen() {}, saveState() {}, setDemo() {},
    on(ev, fn) { (handlers[ev] = handlers[ev] || []).push(fn); return () => {}; },
  };
  const store = createStore(host, { timers: { set: () => 1, clear: () => {} } });
  store.onOpened();
  const reply = (kind, b) => { const last = [...log].reverse().find((r) => r.kind === kind); handlers.reply.forEach((f) => f({ seq: last.seq, kind, ms: 1, source: "synthetic", body: b })); };
  reply("days", fx("days"));
  reply("matrix", fx("matrix")); // catalog
  const before = log.length;
  reply("matrix", fx("matrix")); // the active view: grid
  reply("matrix", fx("matrix")); // lines
  const gridReq = log.slice(before - 1).concat(log).find((r) => r.kind === "matrix" && r.query.top === 5000);
  assert.ok(gridReq, "a matrix read with top 5000 was sent");
  assert.deepEqual(gridReq.query.by, ["class"]);
  assert.equal(store.getState().matrix.purpose, "grid");
});

test("the demo fixture gives a sensible grid: every zone, widths in range", () => {
  const m = buildGrid(fx("matrix"), { direction: "both" });
  assert.ok(m.cells.length >= 8);
  const lay = createGridLayout(m, { width: 200, height: 124 });
  for (const c of m.cells) {
    const lc = lay.layoutCell(c);
    for (const e of lc.edges) assert.ok(e.width >= 1 && e.width <= 7.01, "width " + e.width);
  }
});
