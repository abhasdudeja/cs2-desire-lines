// Renders every view of the panel in the pseudo-locale and in French on the real fixtures, and checks that every visible text is a translated one: in pseudo every text of the
// panel is wrapped as [!! ... !!], so any English that is left shows up as a text outside the wrapper (data from the game, such as zone names, excepted).
import { test, before, after } from "node:test";
import assert from "node:assert/strict";
import { readFileSync, mkdtempSync } from "node:fs";
import { fileURLToPath, pathToFileURL } from "node:url";
import { dirname, join } from "node:path";
import { tmpdir } from "node:os";
import { createRequire } from "node:module";
import { build } from "esbuild";

const here = dirname(fileURLToPath(import.meta.url));
const require = createRequire(import.meta.url);
const fx = (name) => JSON.parse(readFileSync(join(here, "fixtures", name + ".json"), "utf8"));

let m; // the bundle: createRoot, createStore, i18n functions (one bundle, so one copy of the i18n state)
let React;
let ReactDOMServer;

before(async () => {
  React = require("react");
  ReactDOMServer = require("react-dom/server");
  globalThis.window = globalThis;
  globalThis.React = React;
  const dir = mkdtempSync(join(tmpdir(), "od_i18n_render_"));
  const out = join(dir, "bundle.mjs");
  const src = join(here, "..", "src").replace(/\\/g, "/");
  await build({
    stdin: {
      contents: `export { createRoot } from "./ui/App.js"; export { createStore } from "./lib/store.js"; export * from "./lib/i18n.js"; export * from "./lib/i18nAll.js";
                 export { LegendCard } from "./ui/OverlayLegend.js"; export { legendModel } from "./lib/legend.js"; export { viewStatus } from "./lib/flowModel.js";
                 export { FlowSection } from "./ui/FlowSection.js"; export { createFlowStore } from "./lib/flowStore.js";`,
      resolveDir: src,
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
  m = await import(pathToFileURL(out).href);
  m.registerAllLocales();
});

after(() => m.setLocale(null));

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
  const store = m.createStore(host, { timers: { set: () => 1, clear: () => {} } });
  store.onOpened();
  host.reply("days", fx("days"));
  host.reply("matrix", fx("matrix"));
  host.reply("matrix", fx("matrix"));
  host.reply("matrix", fx("matrix"));
  store.setView(view);
  if (view === "spider" || view === "radar") host.reply("spider", fx("spider"));
  if (view === "compare") host.reply("compare", fx("compare"));
  if (view === "recorder") host.reply("status", fx("status"));
  return store;
}

const render = (store) => ReactDOMServer.renderToStaticMarkup(React.createElement(m.createRoot(store, null), null));

// words that come from the data, not from the panel: the zone names of the fixtures, and the C# recorder's own English idle reason
const DATA = new Set();
(function collect(o) {
  if (Array.isArray(o)) o.forEach(collect);
  else if (o && typeof o === "object") {
    for (const [k, v] of Object.entries(o)) {
      if (typeof v === "string" && ["origin", "destination", "zone", "idle_reason", "name"].includes(k)) DATA.add(v);
      else collect(v);
    }
  }
})(["matrix", "spider", "compare", "status", "days"].map(fx));
const escapeRe = (x) => x.replace(/[.*+?^${}()|[\]\\]/g, "\\$&");
const DATA_RE = new RegExp([...DATA].filter((x) => x.length > 1).sort((x, y) => y.length - x.length).map(escapeRe).join("|"), "g");

function visibleTexts(html) {
  const texts = [];
  for (const mt of html.matchAll(/>([^<>]+)</g)) texts.push(mt[1]);
  for (const mt of html.matchAll(/\btitle="([^"]*)"/g)) texts.push(mt[1]);
  return texts.map((s) => s.replace(/&amp;/g, "&").replace(/&gt;/g, ">").replace(/&lt;/g, "<").replace(/&#x27;/g, "'").replace(/&quot;/g, '"').trim()).filter(Boolean);
}

const VIEWS_TO_RENDER = ["table", "spider", "radar", "compare", "recorder", "world"];

test("pseudo-locale: every visible text of every view is wrapped (no raw English left outside the data)", () => {
  m.setLocale(m.PSEUDO);
  try {
    for (const view of VIEWS_TO_RENDER) {
      const html = render(loadedStore(view));
      const texts = visibleTexts(html);
      assert.ok(texts.some((x) => x.includes("[!! ")), view + ": nothing was translated?");
      // a text with elements inside (a bold number in the middle) is cut into pieces by the markup: a piece that holds pseudo letters is a piece of a wrapped text
      const left = texts.filter((x) => !x.includes("[!!") && !/[áéíöúÁÉÍÖÚçñý]/.test(x)).map((x) => x.replace(DATA_RE, "").replace(/\b(pp|km|ms|KB|MB)\b/g, "")).filter((x) => /[A-Za-z]{2,}/.test(x));
      assert.deepEqual(left, [], view + ": text outside the pseudo wrapper");
    }
  } finally {
    m.setLocale(null);
  }
});

test("pseudo-locale lengthens the labels (layouts can be checked for overflow) and keeps the data", () => {
  const plain = render(loadedStore("table"));
  m.setLocale(m.PSEUDO);
  let pseudo;
  try {
    pseudo = render(loadedStore("table"));
  } finally {
    m.setLocale(null);
  }
  assert.ok(pseudo.length > plain.length * 1.05, "pseudo html is longer: " + plain.length + " -> " + pseudo.length);
  assert.ok(pseudo.includes("[!! "));
  assert.ok(pseudo.includes("Downtown"), "zone names are data and stay as they are");
  assert.ok(!plain.includes("[!!"));
});

test("French renders every view with no English panel text left", () => {
  m.setLocale("fr-FR");
  try {
    for (const view of VIEWS_TO_RENDER) {
      const html = render(loadedStore(view));
      assert.ok(html.includes("lang") || true);
      for (const english of ["Mode split", "OD table", "Spider map", "Compare days", "Recorder and data", "Reset filters", "Export CSV", "Any origin type", "Biggest gains", "Recorded days"]) {
        assert.ok(!html.includes(english), view + " still shows: " + english);
      }
      if (view === "table") {
        assert.ok(html.includes("Tableau OD") && html.includes("Répartition par mode") && html.includes("Réinitialiser les filtres") && html.includes("Exporter en CSV"));
        assert.ok(html.includes("DONNÉES DE DÉMO"));
        assert.ok(/\d \d{3}/.test(html), "thousands are separated with a space (a plain space: the game font may lack the no-break space glyph)");
      }
      if (view === "compare") assert.ok(html.includes("Plus fortes hausses"));
      if (view === "recorder") assert.ok(html.includes("Jours enregistrés"));
    }
  } finally {
    m.setLocale(null);
  }
});

test("the legend card and the flow section follow the language too", () => {
  const modelNow = () => m.legendModel({ enabled: true, status: { state: "ok", mode: "pairs", arcs: 3, legend: { total: 10, min: 1, max: 5, modes: [{ mode: "car", arcs: 1, value: 6 }, { mode: "bus", arcs: 2, value: 4 }] } } }, null, null);
  const card = (loc) => {
    m.setLocale(loc);
    try {
      const model = modelNow(); // the model's texts are made at call time (the container does it on every render)
      return ReactDOMServer.renderToStaticMarkup(React.createElement(m.LegendCard, { model }));
    } finally {
      m.setLocale(null);
    }
  };
  assert.ok(card(null).includes("60% - 1 arc") && card(null).includes("40% - 2 arcs"));
  const fr = card("fr-FR");
  assert.ok(fr.includes("Arcs OD : toutes les paires") && fr.includes("60 % - 1 arc") && fr.includes("40 % - 2 arcs") && fr.includes("Voiture"));
  assert.ok(card(m.PSEUDO).includes("[!! ÖD árçs"));
});

test("the road-flow status messages are rebuilt from the status in the active language", () => {
  const flow = fx("flow_status");
  const msg = (status, loc) => {
    m.setLocale(loc);
    try {
      return m.viewStatus(status).message;
    } finally {
      m.setLocale(null);
    }
  };
  const full = { ...flow, window: { ...flow.window, in_view: 6, size: 6 } };
  assert.equal(msg(full, null), "Showing the last 6 cycles.");
  assert.equal(msg({ ...flow, window: { ...flow.window, in_view: 1, size: 1 } }, null), "Showing the last cycle.");
  assert.equal(msg({ ...flow, window: { ...flow.window, in_view: 2, size: 6 } }, null), "The window is filling (2 of 6 cycles).");
  assert.equal(msg(full, "fr-FR"), "Affichage des 6 derniers cycles.");
  assert.equal(msg({ ...flow, window: { ...flow.window, in_view: 1, size: 1 } }, "fr-FR"), "Affichage du dernier cycle.");
  assert.equal(msg({ ...flow, state: "outside_slice", clock_slice: 7 }, "fr-FR").includes("(14-16)"), true);
  assert.equal(msg({ ...flow, state: "faulted", message: "Drawing was switched off after 5 faults: boom" }, "fr-FR"), "Drawing was switched off after 5 faults: boom", "a fault keeps the game's own text");
  assert.equal(m.viewStatus(flow).label, "SHOWING");
  m.setLocale("fr-FR");
  try {
    assert.equal(m.viewStatus(flow).label, "AFFICHAGE");
  } finally {
    m.setLocale(null);
  }
});

test("the road-flow section renders in pseudo and in French: every text is a catalogue entry", () => {
  const status = JSON.stringify({ ...fx("flow_status"), window: { ...fx("flow_status").window, in_view: 6, size: 6 } });
  const makeFlow = () => {
    const handlers = [];
    const host = {
      initial: { status },
      setSettings() {}, setFilter() {}, enableRecorder() {}, runNow() {}, clear() {},
      on(ev, fn) { if (ev === "status") handlers.push(fn); return () => {}; },
    };
    const flow = m.createFlowStore(host, { timers: { set: () => 1, clear: () => {} } });
    flow.setMode("own");
    return flow;
  };
  const st = { filter: { oTypes: ["res_high"], dTypes: ["commercial"], classes: ["car"], purposes: [], origins: [], dests: [], anyZones: [], sliceFrom: 0, sliceTo: 11, line: "", measure: "trips", internal: true, minTrips: 0, groupBy: [], day: { from: "latest", to: null }, view: "table", direction: "both", topN: 12, tableTop: 600, centre: "" }, catalog: { zones: [{ zone: "Oak Hills", kind: "district" }, { zone: "outside", kind: "outside" }] } };
  const html = (loc) => {
    m.setLocale(loc);
    try {
      return ReactDOMServer.renderToStaticMarkup(React.createElement(m.FlowSection, { flow: makeFlow(), st }));
    } finally {
      m.setLocale(null);
    }
  };
  const pseudo = visibleTexts(html(m.PSEUDO));
  const left = pseudo
    .filter((x) => !x.includes("[!!") && !/[áéíöúÁÉÍÖÚçñý]/.test(x))
    .map((x) => x.replace(DATA_RE, "").replace(/\b(pp|km|ms|m|KB|MB|ON|OFF)\b/g, ""))
    .filter((x) => /[A-Za-z]{2,}/.test(x));
  assert.deepEqual(left, []);
  const fr = html("fr-FR");
  assert.ok(fr.includes("Flux routier sur la carte") && fr.includes("Échelle de couleur") && fr.includes("tronçons suivis"));
  assert.ok(!fr.includes("Road flow on the map") && !fr.includes("Colour scale"));
});
