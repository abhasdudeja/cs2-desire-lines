// The in-world legend card: the pure model (what is shown for the arcs and the road-flow overlay) and the rendered card.
import { test, before } from "node:test";
import assert from "node:assert/strict";
import { mkdtempSync } from "node:fs";
import { fileURLToPath, pathToFileURL } from "node:url";
import { dirname, join } from "node:path";
import { tmpdir } from "node:os";
import { createRequire } from "node:module";
import { build } from "esbuild";

import { arcsLegend, flowLegend, legendModel } from "../src/lib/legend.js";
import { viewStatus } from "../src/lib/flowModel.js";

const here = dirname(fileURLToPath(import.meta.url));
const require = createRequire(import.meta.url);

const arcsStatus = {
  state: "ok", mode: "centre", centre: "Cedar Brook", arcs: 20, segments: 474,
  legend: { min: 40, max: 2250, total: 9000, modes: [{ mode: "pedestrian", arcs: 14, value: 6300 }, { mode: "car", arcs: 4, value: 1800 }, { mode: "bus", arcs: 2, value: 900 }] },
};
const flowStatus = {
  state: "showing", message: "Showing the last 6 cycles.", filter_text: "mode car, origin type res, dest type commercial",
  settings: { enabled: true },
  legend: {
    measure: "trips", min: 0.44, median: 1, max: 12.83, total: 3089.8, scale_max: 12.83, scale_mode: "sqrt", auto_scale: true, pieces: 1985, drawn: 1985,
    stops: [{ t: 0, value: 0, color: "#3b6fd8", width_m: 1.8, alpha: 0.4 }, { t: 0.25, value: 0.8, color: "#19b5c8", width_m: 2.8, alpha: 0.5 }, { t: 0.5, value: 3.2, color: "#f2e23b", width_m: 3.9, alpha: 0.6 },
      { t: 0.75, value: 7.2, color: "#ff8a1f", width_m: 4.9, alpha: 0.8 }, { t: 1, value: 12.8, color: "#e0201b", width_m: 6, alpha: 0.9 }],
  },
};

test("arcsLegend: modes with their share, the value range and the centre zone in the title", () => {
  const l = arcsLegend({ enabled: true, status: arcsStatus });
  assert.equal(l.title, "OD arcs: Cedar Brook");
  assert.deepEqual(l.modes.map((m) => m.mode), ["pedestrian", "car", "bus"]);
  assert.ok(Math.abs(l.modes[0].share - 0.7) < 1e-9);
  assert.equal(l.min, 40);
  assert.equal(l.max, 2250);
  assert.equal(arcsLegend({ enabled: true, status: { ...arcsStatus, mode: "pairs" } }).title, "OD arcs: all pairs");
});

test("arcsLegend is null when the overlay is off, not drawing, or has nothing to say", () => {
  assert.equal(arcsLegend(null), null);
  assert.equal(arcsLegend({ enabled: false, status: arcsStatus }), null);
  assert.equal(arcsLegend({ enabled: true, status: { ...arcsStatus, state: "waiting" } }), null);
  assert.equal(arcsLegend({ enabled: true, status: { ...arcsStatus, legend: {} } }), null);
  assert.equal(arcsLegend({ enabled: true, status: { state: "ok" } }), null);
});

test("flowLegend: the colour stops, the three values, the filter text and the scale", () => {
  const l = flowLegend(viewStatus(flowStatus), flowStatus);
  assert.equal(l.title, "Road flow");
  assert.equal(l.subtitle, "mode car, origin type res, dest type commercial");
  assert.equal(l.stops.length, 5);
  assert.equal(l.stops[4].color, "#e0201b");
  assert.equal(l.max, 12.83);
  assert.equal(l.scale, "square-root scale");
  assert.equal(flowLegend(viewStatus({ ...flowStatus, settings: { enabled: false } }), flowStatus), null);
  assert.equal(flowLegend(viewStatus({ ...flowStatus, legend: { ...flowStatus.legend, pieces: 0 } }), flowStatus), null);
  assert.equal(flowLegend(null, null), null);
});

test("legendModel is null when both overlays are off", () => {
  assert.equal(legendModel(null, null, null), null);
  const m = legendModel({ enabled: true, status: arcsStatus }, viewStatus(flowStatus), flowStatus);
  assert.ok(m.arcs && m.flow);
});

let React, ReactDOMServer, mod;
before(async () => {
  React = require("react");
  ReactDOMServer = require("react-dom/server");
  globalThis.window = globalThis;
  globalThis.React = React;
  const dir = mkdtempSync(join(tmpdir(), "od_legend_test_"));
  const out = join(dir, "legend.mjs");
  await build({
    entryPoints: [join(here, "../src/ui/OverlayLegend.js")],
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

test("the card renders both overlays and nothing when there is no model", () => {
  const model = legendModel({ enabled: true, status: arcsStatus }, viewStatus(flowStatus), flowStatus);
  const html = ReactDOMServer.renderToStaticMarkup(React.createElement(mod.LegendCard, { model }));
  assert.ok(html.includes("OD arcs: Cedar Brook"));
  assert.ok(html.includes("Pedestrian") && html.includes("70%"), "mode rows with their share");
  assert.ok(html.includes("2,250 trips") || html.includes("2250 trips"), "the width scale ends at the largest flow");
  assert.ok(html.includes("Road flow") && html.includes("mode car, origin type res, dest type commercial"));
  assert.ok(html.includes("#e0201b") && html.includes("#3b6fd8"), "the colour ramp");
  assert.ok(html.includes("square-root scale"));
  assert.equal(ReactDOMServer.renderToStaticMarkup(React.createElement(mod.LegendCard, { model: null })), "");
});
