// Fixes found in the first real look at the panel in the game (2026-11-28): dropdown lists need an explicit height, the spider labels only the biggest partners, the split-by columns are wide enough.
import { test } from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { fileURLToPath } from "node:url";
import { dirname, join } from "node:path";
import { layoutSpider } from "../src/lib/spiderLayout.js";

const here = dirname(fileURLToPath(import.meta.url));
const read = (f) => readFileSync(join(here, "../src", f), "utf8");

function body(n) {
  const out = [];
  for (let i = 0; i < n; i++) out.push({ zone: "Zone " + i, kind: "district", x: 1000 + 200 * (i % 5), z: 500 + 150 * Math.floor(i / 5), value: 1000 - 30 * i, modes: { pedestrian: 1000 - 30 * i }, distance_m: 1000, bearing_deg: i * 20 });
  return { zone: "Centre", direction: "out", centre: { zone: "Centre", kind: "district", x: 1000, z: 1000, total_out: 5000, total_in: 0, internal: 10, modes_out: { pedestrian: 5000 } }, out, in: [], city_total: 9000, found: true };
}

test("the spider map labels only the ten biggest partners, the list names all of them", () => {
  const lay = layoutSpider(body(18), { width: 540, height: 470, direction: "out", margin: { l: 100, r: 100, t: 36, b: 44 } });
  const partners = lay.nodes.filter((n) => n.kind === "partner");
  assert.equal(partners.length, 18);
  assert.equal(partners.filter((n) => n.label).length, 10);
  assert.ok(partners.slice(0, 10).every((n) => n.label), "the ten biggest carry a label");
  const few = layoutSpider(body(6), { width: 540, height: 470, direction: "out", margin: { l: 100, r: 100, t: 36, b: 44 } });
  assert.equal(few.nodes.filter((n) => n.kind === "partner" && n.label).length, 6);
  const more = layoutSpider(body(18), { width: 540, height: 470, direction: "out", maxLabels: 14, margin: { l: 100, r: 100, t: 36, b: 44 } });
  assert.equal(more.nodes.filter((n) => n.kind === "partner" && n.label).length, 14);
});

test("dropdown lists get an explicit height (rows x row height, at most 260) for the game's Scrollable", () => {
  const w = read("ui/widgets.js");
  assert.ok(w.includes("function ddHeight(rows)") && w.includes("Math.min(DD_MAX, rows * DD_ROW + 10)"));
  assert.equal(w.split("style={{ height: ddHeight(").length - 1, 2, "single and multi-select lists");
});

test("the split-by columns of the OD table have a fixed width and the spider list keeps a gap between name and number", () => {
  assert.ok(read("ui/TableView.js").includes('w: 150, label: dimTitle(g)'));
  assert.ok(/\.od-li \.nm\{[^}]*margin-right:8rem/.test(read("ui/styles.js")));
});
