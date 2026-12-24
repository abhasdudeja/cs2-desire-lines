// Unit tests of the pure modules. The fixtures in test/fixtures are REAL replies of the OD module over the synthetic city
// (regenerate: dotnet run --project tools/OdUiHost -c Release -- --selftest --dump test/fixtures).
import { test } from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { fileURLToPath } from "node:url";
import { dirname, join } from "node:path";

import { fmtInt, fmtPct, fmtDelta, fmtDeltaPct, sliceRangeLabel, shortName, clampInt, fmtNum } from "../src/lib/format.js";
import {
  newFilter, sanitizeFilter, toQuery, daySpec, describe, swapOD, fillCompareDays, matrixDims, toggled, isDefaultFilters, isFullDay, stepZone,
} from "../src/lib/filters.js";
import { buildTable, sortRows, modeEntries, zoneCatalog, buildCompare, sortCompare, lineNames } from "../src/lib/aggregate.js";
import { layoutSpider, mergePartners, strands, separateLabels } from "../src/lib/spiderLayout.js";
import { radarAxes, radarGeometry, partnerAxis } from "../src/lib/radar.js";
import { csvCell, toCsv, parseCsv, exportStem } from "../src/lib/csv.js";

const here = dirname(fileURLToPath(import.meta.url));
const fx = (name) => JSON.parse(readFileSync(join(here, "fixtures", name + ".json"), "utf8"));

// ------------------------------------------------------------------------------------------------ format
test("format helpers", () => {
  assert.equal(fmtInt(1234567), "1,234,567");
  assert.equal(fmtInt(NaN), "-");
  assert.equal(fmtPct(0.1234), "12.3%");
  assert.equal(fmtDelta(12), "+12");
  assert.equal(fmtDelta(-3.4), "-3");
  assert.equal(fmtDelta(0), "0");
  assert.equal(fmtDeltaPct(5.55), "+5.5%".replace("5.5", (5.55).toFixed(1)));
  assert.equal(fmtNum(2.50), "2.5");
  assert.equal(sliceRangeLabel(0, 11), "all day");
  assert.equal(sliceRangeLabel(3, 4), "06-10");
  assert.equal(sliceRangeLabel(5, 5), "10-12");
  assert.equal(shortName("A very long district name indeed", 10), "A very ...");
  assert.equal(clampInt("abc", 1, 5, 3), 3);
  assert.equal(clampInt(99, 1, 5, 3), 5);
});

// ------------------------------------------------------------------------------------------------ filters
test("default filter builds the matrix query", () => {
  const f = newFilter();
  const q = toQuery(f, "matrix");
  assert.equal(q.day, "latest");
  assert.deepEqual(q.by, ["class"]);
  assert.equal(q.top, 600);
  assert.equal(q.slice, undefined);
  assert.equal(q.class, undefined);
  assert.ok(isDefaultFilters(f));
});

test("origin and destination typologies, zones, time, mode and purpose reach the query", () => {
  const f = newFilter();
  f.day = { from: 21, to: 23 };
  f.sliceFrom = 3;
  f.sliceTo = 4;
  f.oTypes = ["res_high", "res_low"];
  f.dTypes = ["commercial"];
  f.origins = ["Downtown", "Harbor East"];
  f.dests = ["Westside"];
  f.anyZones = ["Old Town", "Midtown"];
  f.classes = ["car", "bus"];
  f.purposes = ["work"];
  f.line = " Bus 12 ";
  f.minTrips = 5;
  f.internal = false;
  f.groupBy = ["purpose", "slice"];
  const q = toQuery(f, "matrix");
  assert.equal(q.day, "21-23");
  assert.equal(q.slice, "3-4");
  assert.deepEqual(q.o_type, ["res_high", "res_low"]);
  assert.deepEqual(q.d_type, ["commercial"]);
  assert.deepEqual(q.origin, ["Downtown", "Harbor East"]);
  assert.deepEqual(q.dest, ["Westside"]);
  assert.deepEqual(q.any_zone, ["Old Town", "Midtown"]);
  for (const kind of ["spider", "compare"]) assert.deepEqual(toQuery(f, kind).any_zone, ["Old Town", "Midtown"], kind);
  assert.deepEqual(q.class, ["car", "bus"]);
  assert.deepEqual(q.purpose, ["work"]);
  assert.equal(q.line, "Bus 12");
  assert.equal(q.min, 5);
  assert.equal(q.internal, false);
  assert.deepEqual(q.by, ["class", "purpose", "slice"]);
  assert.deepEqual(matrixDims(f), ["class", "purpose", "slice"]);
  assert.ok(describe(f).join(" | ").includes("origin type Res high, Res low"));
});

test("spider and compare queries", () => {
  const f = newFilter();
  f.centre = "Downtown";
  f.direction = "out";
  f.topN = 7;
  f.cmpA = { from: 21, to: null };
  f.cmpB = { from: 22, to: 22 };
  const s = toQuery(f, "spider", { radar: "top" });
  assert.equal(s.zone, "Downtown");
  assert.equal(s.direction, "out");
  assert.equal(s.top_n, 7);
  assert.equal(s.radar, "top");
  const c = toQuery(f, "compare");
  assert.equal(c.day_a, "21");
  assert.equal(c.day_b, "22");
  assert.equal(c.per_day, true);
  assert.equal(c.sort, "delta");
});

test("day specs", () => {
  assert.equal(daySpec({ from: "latest", to: null }), "latest");
  assert.equal(daySpec({ from: "all", to: null }), "all");
  assert.equal(daySpec({ from: 23, to: 21 }), "21-23");
  assert.equal(daySpec({ from: 5, to: 5 }), "5");
  assert.equal(daySpec(null), "latest");
});

test("sanitizeFilter keeps a restored state valid", () => {
  const f = sanitizeFilter({ sliceFrom: 9, sliceTo: 2, topN: 9999, direction: "sideways", classes: ["car", 5, null], groupBy: ["slice", "evil"], day: { from: "x" }, view: "nope", line: 5 });
  assert.equal(f.sliceFrom, 2);
  assert.equal(f.sliceTo, 9);
  assert.equal(f.topN, 100);
  assert.equal(f.direction, "both");
  assert.deepEqual(f.classes, ["car"]);
  assert.deepEqual(f.groupBy, ["slice"]);
  assert.deepEqual(f.day, { from: "latest", to: null });
  assert.equal(f.view, "table");
  assert.equal(f.line, "");
  assert.deepEqual(sanitizeFilter(null), newFilter());
});

test("swapOD swaps zones and types; toggled and compare days", () => {
  const f = newFilter();
  f.oTypes = ["outside"];
  f.dTypes = ["res_low"];
  f.origins = ["A"];
  const g = swapOD(f);
  assert.deepEqual(g.oTypes, ["res_low"]);
  assert.deepEqual(g.dTypes, ["outside"]);
  assert.deepEqual(g.dests, ["A"]);
  assert.deepEqual(toggled(["a"], "b"), ["a", "b"]);
  assert.deepEqual(toggled(["a", "b"], "a"), ["b"]);
  const h = fillCompareDays(newFilter(), [20, 21, 22, 23]);
  assert.equal(h.cmpA.from, 22);
  const open = fillCompareDays(newFilter(), [{ day: 21, closed: true }, { day: 22, closed: true }, { day: 23, closed: false }]);
  assert.deepEqual([open.cmpA.from, open.cmpB.from], [21, 22], "an open day is skipped");
  assert.ok(isFullDay(h));
});

// ------------------------------------------------------------------------------------------------ aggregate
test("buildTable groups matrix rows by pair and computes shares and the mode split", () => {
  const body = fx("matrix");
  const t = buildTable(body, []);
  assert.ok(t.count > 10);
  const sum = t.rows.reduce((s, r) => s + r.value, 0);
  assert.equal(Math.round(sum), Math.round(t.total));
  assert.equal(Math.round(t.total), body.totals.value);
  const share = t.rows.reduce((s, r) => s + r.share, 0);
  assert.ok(Math.abs(share - 1) < 1e-9);
  const dt = t.rows.find((r) => r.origin === "Downtown" && r.destination === "Downtown");
  assert.ok(dt && dt.modes.pedestrian > 0 && dt.modes.car > 0);
  assert.equal(dt.dominant, Object.entries(dt.modes).sort((a, b) => b[1] - a[1])[0][0]);
  sortRows(t.rows, "value", "desc");
  assert.ok(t.rows[0].value >= t.rows[1].value);
  sortRows(t.rows, "origin", "asc");
  assert.ok(t.rows[0].origin.localeCompare(t.rows[t.rows.length - 1].origin) <= 0);
});

test("buildTable with extra dimensions splits the pair rows", () => {
  const body = fx("matrix_by_many");
  const none = buildTable(body, []);
  const byPurpose = buildTable(body, ["purpose"]);
  assert.ok(byPurpose.count > none.count);
  assert.equal(Math.round(byPurpose.total), Math.round(none.total));
  const r = byPurpose.rows[0];
  assert.ok(typeof r.dims.purpose === "string" && r.dims.purpose.length > 0);
  const bySlice = buildTable(body, ["slice"]);
  sortRows(bySlice.rows, "slice", "asc");
  assert.ok(Number(bySlice.rows[0].dims.slice) <= Number(bySlice.rows[bySlice.rows.length - 1].dims.slice));
});

test("zone catalog and line names", () => {
  const z = zoneCatalog(fx("matrix"));
  assert.ok(z.length >= 10);
  assert.ok(z.find((q) => q.zone === "Downtown" && q.x === 0 && q.z === 0));
  assert.ok(z.find((q) => q.zone === "outside" && q.kind === "outside"));
  assert.deepEqual(modeEntries({ car: 3, bus: 1, taxi: 0 }).map((e) => e[0]), ["car", "bus"]);
  assert.ok(lineNames({ rows: [{ line: "Bus 12+Bus 27" }, { line: "Bus 5" }] }).join() === "Bus 12,Bus 27,Bus 5");
});

test("buildCompare picks gains and losses", () => {
  const c = buildCompare(fx("compare"), 5);
  assert.ok(c.rows.length > 5);
  assert.ok(c.gains.every((r) => r.delta > 0));
  assert.ok(c.losses.every((r) => r.delta < 0));
  assert.ok(c.gains.length <= 5);
  assert.equal(c.totalA, 33448);
  assert.equal(c.totalB, 41611);
  sortCompare(c.rows, "delta", "asc");
  assert.ok(c.rows[0].delta <= c.rows[1].delta);
});

// ------------------------------------------------------------------------------------------------ spider
test("spider layout places the centre and partners inside the chart with scaled widths", () => {
  const body = fx("spider");
  const lay = layoutSpider(body, { width: 640, height: 560, direction: "both" });
  assert.ok(!lay.empty);
  assert.equal(lay.centre.zone, "Downtown");
  const partners = lay.nodes.filter((n) => n.kind === "partner");
  assert.equal(partners.length, lay.edges.length);
  assert.ok(partners.length >= 5);
  for (const n of lay.nodes) {
    assert.ok(n.x >= 0 && n.x <= 640 && n.y >= 0 && n.y <= 560, n.zone + " inside the chart");
  }
  // widths follow the trips: the biggest partner gets the widest line
  const widest = [...lay.edges].sort((a, b) => b.width - a.width)[0];
  const biggest = [...lay.partners].sort((a, b) => b.value - a.value)[0];
  assert.equal(widest.zone, biggest.zone);
  assert.ok(lay.edges.every((e) => e.width >= 2 && e.width <= 20.01));
  // colour follows the dominant mode
  assert.ok(lay.edges.every((e) => /^#[0-9a-f]{6}$/i.test(e.color)));
  // geography is kept: Maple Junction lies west of Downtown, Riverside east
  const maple = lay.nodes.find((n) => n.zone === "Maple Junction");
  const river = lay.nodes.find((n) => n.zone === "Riverside");
  if (maple && river) {
    assert.ok(maple.x < lay.centre.x && river.x > lay.centre.x);
  }
  assert.ok(lay.scaleBar && lay.scaleBar.px > 0);
});

test("spider direction out and in use only their own lists", () => {
  const body = fx("spider");
  const out = mergePartners(body, "out");
  const inn = mergePartners(body, "in");
  assert.ok(out.every((p) => p.in === 0));
  assert.ok(inn.every((p) => p.out === 0));
  const both = mergePartners(body, "both");
  const outSum = out.reduce((s, p) => s + p.value, 0);
  const inSum = inn.reduce((s, p) => s + p.value, 0);
  assert.equal(Math.round(both.reduce((s, p) => s + p.value, 0)), Math.round(outSum + inSum));
});

test("unknown zone and missing coordinates do not break the layout", () => {
  const lay = layoutSpider(fx("spider_unknown"), {});
  assert.ok(lay.empty);
  const body = JSON.parse(JSON.stringify(fx("spider")));
  for (const p of body.out) { p.x = null; p.z = null; }
  const lay2 = layoutSpider(body, { direction: "out" });
  assert.ok(lay2.edges.length > 0 && lay2.edges.every((e) => e.noCoords));
  assert.ok(lay2.nodes.every((n) => Number.isFinite(n.x) && Number.isFinite(n.y)));
});

test("strands split a thick line by mode share", () => {
  const s = strands({ car: 60, bus: 30, taxi: 2, pedestrian: 8 }, 12);
  assert.ok(s.length >= 2);
  assert.ok(Math.abs(s.reduce((a, b) => a + b.width, 0) - 12) < 1e-9);
  assert.equal(strands({ car: 5 }, 3).length, 1);
});

test("separateLabels removes overlaps", () => {
  const l = [{ labelY: 100 }, { labelY: 101 }, { labelY: 102 }];
  separateLabels(l, 400);
  assert.ok(l[1].labelY - l[0].labelY >= 13 && l[2].labelY - l[1].labelY >= 13);
});

// ------------------------------------------------------------------------------------------------ radar
test("radar axes come from the spider radar block plus the partner axis", () => {
  const axes = radarAxes(fx("spider"), "Downtown");
  const keys = axes.map((a) => a.key);
  for (const k of ["typology", "modes", "purposes", "time_of_day", "compass", "partners"]) assert.ok(keys.includes(k), "axis " + k);
  const ty = axes.find((a) => a.key === "typology");
  assert.equal(ty.labels.length, ty.out.length);
  assert.ok(Math.abs(ty.out.reduce((s, v) => s + v, 0) - 1) < 0.02);
  assert.ok(partnerAxis(fx("spider")).labels.length >= 3);
});

test("radar geometry: points lie within the rings, axis 0 points up", () => {
  const labels = ["a", "b", "c", "d"];
  const g = radarGeometry(labels, [{ key: "out", name: "out", color: "#fff", values: [0.5, 0.25, 0, 0.1] }], 400, 4);
  assert.equal(g.axes.length, 4);
  assert.ok(Math.abs(g.axes[0].x - g.cx) < 1e-6 && g.axes[0].y < g.cy);
  assert.equal(g.rings.length, 4);
  assert.ok(g.max >= 0.5);
  const d0 = g.polygons[0].dots[0];
  assert.ok(Math.hypot(d0.x - g.cx, d0.y - g.cy) <= g.R + 1e-6);
  assert.equal(Math.round(Math.hypot(g.polygons[0].dots[2].x - g.cx, g.polygons[0].dots[2].y - g.cy)), 0);
  assert.ok(radarGeometry(["a", "b"], [], 400).degenerate);
});

// ------------------------------------------------------------------------------------------------ csv
test("csv quoting round trips and neutralises formulas", () => {
  assert.equal(csvCell('a,b'), '"a,b"');
  assert.equal(csvCell('say "hi"'), '"say ""hi"""');
  assert.equal(csvCell("=SUM(A1)"), "'=SUM(A1)");
  assert.equal(csvCell("-12"), "-12");
  assert.equal(csvCell(-12.5), "-12.5");
  assert.equal(csvCell(null), "");
  const cols = [{ key: "a", title: "a" }, { key: "b", title: "b,c" }];
  const text = toCsv(cols, [{ a: 1, b: "x\ny" }, { a: 2, b: 'q"z' }]);
  const back = parseCsv(text);
  assert.deepEqual(back[0], ["a", "b,c"]);
  assert.deepEqual(back[1], ["1", "x\ny"]);
  assert.deepEqual(back[2], ["2", 'q"z']);
  assert.equal(exportStem("table", "21-23", "06-10"), "od_table_21-23_t06-10");
});

test("isDefaultFilters notices a change", () => {
  const f = newFilter();
  f.line = "x";
  assert.ok(!isDefaultFilters(f));
});

test("the either-end district filter: sanitised, cloned, described, counted as a filter", () => {
  const f = sanitizeFilter({ anyZones: ["Downtown", 7, ""] });
  assert.deepEqual(f.anyZones, ["Downtown"]);
  assert.deepEqual(sanitizeFilter({ origins: ["Downtown"] }).anyZones, [], "a state saved by an older version has no such field");
  assert.ok(!isDefaultFilters(f));
  assert.ok(describe(f).includes("either end Downtown"));
  assert.equal(toQuery(newFilter(), "matrix").any_zone, undefined);
});

test("stepZone walks the districts by name, wraps, and skips cells and outside", () => {
  const zones = [["outside", "outside"], ["Westside", "district"], ["cell_3_-2", "cell"], ["Downtown", "district"], ["Harbor", "district"]].map(([zone, kind]) => ({ zone, kind }));
  assert.equal(stepZone(zones, "Downtown", 1), "Harbor");
  assert.equal(stepZone(zones, "Westside", 1), "Downtown");
  assert.equal(stepZone(zones, "Downtown", -1), "Westside");
  assert.equal(stepZone(zones, "outside", 1), "Downtown");
  assert.equal(stepZone(zones, "", -1), "Westside");
  assert.equal(stepZone([], "", 1), null);
  assert.equal(stepZone([zones[1]], "Westside", 1), null, "nowhere to go");
  assert.equal(stepZone([zones[0], zones[2]], "outside", 1), "cell_3_-2", "no districts: every zone");
});
