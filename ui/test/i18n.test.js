// Localisation tests: the key set, the languages, the number / plural rules, the pseudo-locale, and a scan of the source for text that is still a raw English literal.
import { test, before, after } from "node:test";
import assert from "node:assert/strict";
import { readFileSync, readdirSync } from "node:fs";
import { fileURLToPath } from "node:url";
import { dirname, join, relative } from "node:path";

import {
  t, tFor, tParts, gameId, shortKey, placeholders, registerCatalog, setLocale, getLocale, bindGameTranslate, pseudoize, pluralCategory, formatInt, hasKey, allKeys,
  PLURAL_CATEGORIES, PLURAL_RULE_IDS, PSEUDO,
} from "../src/lib/i18n.js";
import { MODES, PURPOSE_GROUPS, TYPOLOGIES, TYPE_IDS, fmtInt, fmtNum, fmtPct, fmtMs, fmtBytes, fmtDeltaPct, sliceRangeLabel, typeLabel, modeLabel } from "../src/lib/format.js";
import { describe as describeFilter, newFilter, GROUP_DIMS, VIEWS, DIRECTIONS, MEASURES } from "../src/lib/filters.js";
import { AXIS_KEYS } from "../src/lib/radar.js";
import { STATES } from "../src/lib/flowModel.js";
import { literalsOfFile, literalsOfSource, looksEnglish } from "./helpers/literals.js";

const here = dirname(fileURLToPath(import.meta.url));
const root = join(here, "..");
const readJson = (p) => JSON.parse(readFileSync(p, "utf8"));
const en = readJson(join(root, "locales", "en-US.json"));
const localeFiles = readdirSync(join(root, "locales")).filter((f) => f.endsWith(".json"));
const sources = (dir) => readdirSync(join(root, "src", dir)).filter((f) => f.endsWith(".js")).map((f) => join(root, "src", dir, f));

before(async () => {
  const { registerAllLocales } = await import("../src/lib/i18nAll.js");
  registerAllLocales();
});
after(() => {
  setLocale(null);
  bindGameTranslate(null);
});

// ------------------------------------------------------------------------------------------------------------------------ the catalogues

test("every locale file is a flat string table with valid keys, and en-US is the superset source", () => {
  assert.ok(localeFiles.includes("en-US.json") && localeFiles.includes("fr-FR.json"));
  for (const f of localeFiles) {
    const d = readJson(join(root, "locales", f));
    for (const [k, v] of Object.entries(d)) {
      assert.equal(typeof v, "string", f + " " + k);
      assert.ok(/^[A-Z][A-Za-z]*(\.[A-Za-z0-9_]+)+$/.test(k), "key format: " + k);
      assert.ok(/^CS2Od\.[\w$]+\[[-a-zA-Z0-9+/*._&<> ]+\]$/.test(gameId(k)), "the game's id format accepts " + gameId(k));
      assert.equal(shortKey(gameId(k)), k);
    }
  }
});

test("plural variants: a key with .other has no plain sibling, variants use known categories", () => {
  for (const k of Object.keys(en)) {
    const m = /^(.*)\.(zero|one|two|few|many|other)$/.exec(k);
    if (!m) continue;
    assert.ok(en[m[1] + ".other"] !== undefined, k + " needs an .other variant");
    assert.equal(en[m[1]], undefined, m[1] + " is a plural group, it must not also be a plain key");
    assert.ok(PLURAL_CATEGORIES.includes(m[2]));
  }
});

test("meta entries: locale id, plural rule and separators are present and valid in every language", () => {
  for (const f of localeFiles) {
    const d = readJson(join(root, "locales", f));
    assert.equal(d["Meta.Locale"] + ".json", f);
    assert.ok(PLURAL_RULE_IDS.includes(d["Meta.Plural"]), f + " plural rule " + d["Meta.Plural"]);
    assert.equal(typeof d["Meta.DecimalSeparator"], "string");
    assert.equal(typeof d["Meta.GroupSeparator"], "string");
    assert.notEqual(d["Meta.DecimalSeparator"], d["Meta.GroupSeparator"]);
    assert.ok(d["Meta.Status"].length > 10);
  }
  assert.match(readJson(join(root, "locales", "fr-FR.json"))["Meta.Status"], /MACHINE TRANSLATION, UNTRUSTED/);
});

test("every other language has exactly the keys and placeholders of en-US, and really translates it", () => {
  for (const f of localeFiles.filter((x) => x !== "en-US.json")) {
    const d = readJson(join(root, "locales", f));
    const missing = Object.keys(en).filter((k) => d[k] === undefined);
    const extra = Object.keys(d).filter((k) => en[k] === undefined);
    assert.deepEqual(missing, [], f + " is missing keys");
    assert.deepEqual(extra, [], f + " has keys en-US does not have");
    for (const k of Object.keys(en)) {
      if (k.endsWith(".other") || k.endsWith(".one")) continue; // variants: a language may use other placeholders in a form that has no number (checked below)
      assert.deepEqual([...placeholders(d[k])].sort(), [...placeholders(en[k])].sort(), f + " placeholders of " + k);
    }
    for (const k of Object.keys(en).filter((x) => x.endsWith(".other"))) {
      assert.deepEqual([...placeholders(d[k])].sort(), [...placeholders(en[k])].sort(), f + " placeholders of " + k);
    }
    // a language file that is a copy of English is not a translation: allow technical words that are the same in French
    const same = Object.keys(en).filter((k) => !k.startsWith("Meta.") && d[k] === en[k]);
    assert.ok(same.length / Object.keys(en).length < 0.12, f + " keeps " + same.length + " entries identical to English: " + same.join(", "));
  }
});

test("the C# options table (OdLocale.cs) has the same logical keys in every language and matching placeholders", () => {
  const src = readFileSync(join(root, "..", "src", "CS2Od", "Ui", "OdLocale.cs"), "utf8");
  const table = (name) => {
    const m = new RegExp("static readonly string\\[,\\] " + name + " = new string\\[,\\]\\s*\\{([\\s\\S]*?)\\n\\s*\\};").exec(src);
    assert.ok(m, "table " + name);
    const out = {};
    for (const e of m[1].matchAll(/\{\s*"([A-Za-z0-9_.]+)"\s*,\s*"((?:[^"\\]|\\.)*)"\s*\}/g)) out[e[1]] = e[2];
    return out;
  };
  const enT = table("EnUs");
  const frT = table("FrFr");
  assert.ok(Object.keys(enT).length >= 20, "the table has the options page strings");
  assert.deepEqual(Object.keys(frT).sort(), Object.keys(enT).sort());
  for (const k of Object.keys(enT)) assert.deepEqual(placeholders(frT[k]).sort(), placeholders(enT[k]).sort(), k);
});

// ------------------------------------------------------------------------------------------------------------------------ the keys used by the source

function allSourceFiles() {
  return [...sources("ui"), ...sources("lib"), ...sources("host"), join(root, "src", "index.js")];
}

const AREAS = new Set(Object.keys(en).map((k) => k.split(".")[0]));
const KEYLIKE = new RegExp("^(" + [...AREAS].join("|") + ")\\.[A-Za-z0-9_.]*$");

async function keyLiterals() {
  const used = new Map(); // literal -> file
  for (const file of allSourceFiles()) {
    const { all } = await literalsOfFile(file);
    for (const s of all) if (KEYLIKE.test(s)) used.set(s, relative(root, file));
  }
  return used;
}

test("every text key written in the source exists in en-US (a literal ending in a dot is a prefix of computed keys)", async () => {
  const used = await keyLiterals();
  assert.ok(used.size > 150, "found " + used.size + " key literals");
  for (const [lit, file] of used) {
    if (lit.endsWith(".")) assert.ok(Object.keys(en).some((k) => k.startsWith(lit)), file + ": no key starts with " + lit);
    else assert.ok(hasKey(lit), file + ": unknown text key " + lit);
  }
});

test("every key of en-US is used by the source (directly, as a plural group or through a computed prefix)", async () => {
  const used = [...(await keyLiterals()).keys()];
  const unused = [];
  for (const k of Object.keys(en)) {
    if (k.startsWith("Meta.")) continue;
    const base = /^[^.]+\.[^.]+\./.test(k) ? k.replace(/\.(zero|one|two|few|many|other)$/, "") : k; // "Mode.other" is a mode, "Export.Ready.other" a plural form
    if (used.includes(base) || used.some((u) => u.endsWith(".") && base.startsWith(u))) continue;
    unused.push(k);
  }
  assert.deepEqual(unused, [], "keys nothing refers to");
});

test("the computed keys of the fixed vocabularies all exist (modes, purposes, types, axes, tabs, directions, states ...)", () => {
  const need = [];
  for (const m of MODES) need.push("Mode." + m);
  for (const p of PURPOSE_GROUPS) need.push("Purpose." + p);
  for (const id of [...TYPE_IDS, "unknown"]) need.push("Type." + id);
  for (const ty of TYPOLOGIES) need.push("Type." + ty);
  for (const a of AXIS_KEYS) need.push("Axis." + a);
  for (const c of ["N", "NE", "E", "SE", "S", "SW", "W", "NW"]) need.push("Compass." + c);
  for (const g of GROUP_DIMS) need.push("Table.Dim." + g);
  for (const v of VIEWS) need.push("Tab." + v);
  for (const d of ["out", "in", "both"]) need.push("Spider.Dir." + d, "World.Legend.Centre." + d);
  for (const m of MEASURES) need.push("Unit.Lower." + m, "Unit.Col." + m, "Flow.Unit." + m);
  for (const s of Object.keys(STATES)) need.push("Flow.State." + s + ".Badge");
  for (const s of ["off", "waiting", "ok", "empty", "error", "demo", "disabled", "unknown"]) need.push("World.State." + s);
  for (const k of need) assert.ok(hasKey(k), "missing " + k);
  assert.deepEqual(DIRECTIONS, ["out", "in", "both"]);
});

// ------------------------------------------------------------------------------------------------------------------------ no raw English in the components

test("the scanner finds JSX text, string props and phrases, and ignores keys, numbers and expressions", async () => {
  const bad = await literalsOfSource('const A = () => <div title="Close it" className="od-x"><b>Hello world</b>{"·"}{t("Tab.table")}<Btn label="Save" onClick={f}>Go</Btn></div>;');
  assert.deepEqual(bad.children.filter(looksEnglish).sort(), ["Go", "Hello world"]);
  assert.deepEqual(bad.props.filter((p) => looksEnglish(p.value)).map((p) => p.name + "=" + p.value).sort(), ["label=Save", "title=Close it"]);
  const ok = await literalsOfSource('const A = () => <div className="od-x"><b>{t("Tab.table")}</b>{"▼"}{n + " " + t("X.y")}</div>;');
  assert.deepEqual(ok.children.filter(looksEnglish), []);
  assert.deepEqual(ok.props, []);
});

// texts that are allowed to stay literal: symbols, a unit, a CSS value ... (exact strings, with the reason)
const ALLOWED_TEXT = new Set([
  "#", // table rank header is also a catalogue key; kept literal nowhere
]);

test("no component draws a raw English literal: JSX text and label/title/... props are all keys or symbols", async () => {
  const offenders = [];
  for (const file of sources("ui")) {
    const { children, props } = await literalsOfFile(file);
    const rel = relative(root, file);
    for (const c of children) if (looksEnglish(c) && !ALLOWED_TEXT.has(c)) offenders.push(rel + " text: " + JSON.stringify(c));
    for (const p of props) if (looksEnglish(p.value) && !ALLOWED_TEXT.has(p.value)) offenders.push(rel + " " + p.name + ": " + JSON.stringify(p.value));
  }
  assert.deepEqual(offenders, [], "raw English in the components (move them to ui/locales/en-US.json and use t())");
});

test("no library module returns a raw English phrase in a label / title / message / note property", async () => {
  const offenders = [];
  for (const file of sources("lib")) {
    if (file.endsWith("i18n.js") || file.endsWith("views.js")) continue; // views.js: CSV column names, machine identifiers that stay English (docs/LOCALISATION.md)
    const { props } = await literalsOfFile(file);
    for (const p of props) if (looksEnglish(p.value)) offenders.push(relative(root, file) + " " + p.name + ": " + JSON.stringify(p.value));
  }
  assert.deepEqual(offenders, []);
});

// words and technical strings that may appear inside string literals of the components without being text on screen
const TECHNICAL = [
  /rem\b|px\b|rgba?\(|#[0-9a-f]{3,8}\b|translate|linear-gradient|solid |inset |none|absolute|fixed|flex|pointer/i, // CSS values
  /^(xMidYMid meet|butt|round|start|middle|end|currentColor|od-[\w-]+|fl-[\w-]+|odl-[\w-]+)/, // SVG attributes and class names
];

test("no string literal of a component looks like an English phrase (two or more words)", async () => {
  const offenders = [];
  for (const file of sources("ui")) {
    if (file.endsWith("styles.js") || file.endsWith("flowStyles.js")) continue; // CSS text
    if (file.endsWith("jsx.js")) continue; // a developer error thrown when React is missing, never shown in the panel
    const { all } = await literalsOfFile(file);
    for (const s of all) {
      if (KEYLIKE.test(s)) continue;
      if (!/[A-Za-z]{2,}[ ][A-Za-z]{2,}/.test(s)) continue;
      if (TECHNICAL.some((re) => re.test(s))) continue;
      offenders.push(relative(root, file) + ": " + JSON.stringify(s));
    }
  }
  assert.deepEqual(offenders, []);
});

// ------------------------------------------------------------------------------------------------------------------------ t(), plurals, numbers

test("t: placeholders, numbers in params, plural variants, missing keys", () => {
  setLocale(null);
  assert.equal(t("Tab.table"), "OD table");
  assert.equal(t("Day.Option", { DAY: "7" }), "Day 7");
  assert.equal(t("Export.Ready", { COUNT: 1 }), "1 row ready to export. Files go to ModsData/CS2Od/od_exports.");
  assert.equal(t("Export.Ready", { COUNT: 1234 }), "1,234 rows ready to export. Files go to ModsData/CS2Od/od_exports.");
  assert.equal(t("Export.Ready", { COUNT: 0 }).startsWith("0 rows"), true);
  assert.equal(t("Day.Option"), "Day {DAY}", "a missing param stays visible");
  const warn = console.warn;
  const seen = [];
  console.warn = (m) => seen.push(m);
  try {
    assert.equal(t("No.Such.Key"), "No.Such.Key");
    assert.equal(t("No.Such.Key"), "No.Such.Key");
  } finally {
    console.warn = warn;
  }
  assert.equal(seen.length, 1, "a missing key is reported once");
  assert.deepEqual(tParts("Summary.Table", { PAIRS: { a: 1 }, TOTAL: "5", UNIT: "trips" }).filter((p) => typeof p === "object").length, 1);
});

test("plural rules of the shipped and the prepared languages", () => {
  assert.equal(pluralCategory(1, "one_other"), "one");
  assert.equal(pluralCategory(0, "one_other"), "other");
  assert.equal(pluralCategory(0, "fr"), "one");
  assert.equal(pluralCategory(1.5, "fr"), "one");
  assert.equal(pluralCategory(2, "fr"), "other");
  assert.equal(pluralCategory(7, "other"), "other");
  assert.deepEqual([1, 2, 5, 11, 21, 22, 25].map((n) => pluralCategory(n, "ru")), ["one", "few", "many", "many", "one", "few", "many"]);
  assert.deepEqual([1, 2, 5, 12, 22].map((n) => pluralCategory(n, "pl")), ["one", "few", "many", "many", "few"]);
});

test("French: separators, plural, units, translated vocabularies (the proof language)", () => {
  setLocale("fr-FR");
  try {
    assert.equal(getLocale(), "fr-FR");
    assert.equal(fmtInt(1234567), "1 234 567");
    assert.equal(fmtNum(2.5), "2,5");
    assert.equal(fmtPct(0.1234), "12,3 %");
    assert.equal(fmtDeltaPct(5.55), "+" + (5.55).toFixed(1).replace(".", ",") + " %");
    assert.equal(fmtMs(3.14), "3,1 ms");
    assert.equal(fmtBytes(2048), "2,0 Ko");
    assert.equal(sliceRangeLabel(0, 11), "toute la journée");
    assert.equal(modeLabel("pedestrian"), "Piéton");
    assert.equal(typeLabel("res_high"), "Rés. dense");
    assert.equal(modeLabel("hovercraft"), "Hovercraft", "an id without a text is capitalised, not lost");
    assert.equal(t("Export.Ready", { COUNT: 1 }).startsWith("1 ligne prête"), true);
    assert.equal(t("Export.Ready", { COUNT: 1500 }).startsWith("1 500 lignes prêtes"), true);
    assert.equal(t("Legend.Arcs.ModeLine", { PCT: "40", COUNT: 0 }), "40 % - 0 arc", "French: 0 is singular");
    const f = newFilter();
    f.classes = ["car", "bus"];
    assert.ok(describeFilter(f).includes("mode Voiture, Bus"));
    assert.equal(tFor("en-US")("Tab.table"), "OD table", "an export can force English");
  } finally {
    setLocale(null);
  }
  assert.equal(fmtInt(1234567), "1,234,567");
  assert.equal(modeLabel("pedestrian"), "Pedestrian");
});

test("an unknown locale id is refused and the language stays", () => {
  setLocale("fr-FR");
  assert.equal(setLocale("xx-XX"), false);
  assert.equal(getLocale(), "fr-FR");
  assert.equal(setLocale(""), true);
  assert.equal(getLocale(), null);
});

test("pseudo-locale: wraps and lengthens, keeps placeholders, leaves numbers and meta alone", () => {
  setLocale(PSEUDO);
  try {
    const s = t("Tab.table");
    assert.ok(s.startsWith("[!! ") && s.endsWith(" !!]"), s);
    assert.ok(s.length > "OD table".length * 1.5);
    assert.equal(t("Day.Option", { DAY: "7" }).includes("7"), true);
    assert.equal(fmtInt(1234), "1,234");
    assert.match(t("Export.Ready", { COUNT: 2 }), /^\[!! 2 r/);
  } finally {
    setLocale(null);
  }
  const p = pseudoize("Show {SHOWN} more");
  assert.ok(p.includes("{SHOWN}") && p.startsWith("[!! ") && p.length > 20);
  for (const k of allKeys()) {
    if (k.startsWith("Meta.")) continue;
    for (const ph of placeholders(pseudoize(en[k]))) assert.ok(placeholders(en[k]).includes(ph), k);
  }
});

// ------------------------------------------------------------------------------------------------------------------------ the game's translate function

test("in the game: the text comes from the game's translate (with the en-US text as its fallback), plurals and numbers follow the game's language", () => {
  const calls = [];
  const fr = JSON.parse(readFileSync(join(root, "locales", "fr-FR.json"), "utf8"));
  // a stand-in for useLocalization().translate with a French dictionary registered under the game's ids: missing ids give the fallback, or null without one
  const translate = (id, fallback) => {
    calls.push(id);
    const k = shortKey(id);
    if (k && fr[k] !== undefined) return fr[k];
    return fallback === undefined ? null : fallback;
  };
  bindGameTranslate(translate);
  try {
    assert.equal(t("Tab.table"), "Tableau OD");
    assert.ok(calls.includes("CS2Od.Tab[table]"));
    assert.equal(fmtInt(1234567), "1 234 567", "separators come from the game's language through the catalogue's Meta entries");
    assert.equal(t("Export.Ready", { COUNT: 1 }).startsWith("1 ligne"), true);
    // a game without our fr entry (another language or a failed registration) falls back to the bundled English per key
    bindGameTranslate((id, fb) => (id === "CS2Od.Meta[Plural]" ? "ru" : fb === undefined ? null : fb));
    assert.equal(t("Tab.table"), "OD table");
    assert.equal(t("Export.Ready", { COUNT: 3 }).startsWith("3 rows"), true, "Russian 'few' has no English variant: falls back to .other");
    bindGameTranslate(() => {
      throw new Error("the game's hook is gone");
    });
    assert.equal(t("Tab.table"), "OD table", "a throwing translate never breaks the panel");
  } finally {
    bindGameTranslate(null);
  }
});

test("formatInt keeps its old behaviour in English", () => {
  setLocale(null);
  assert.equal(formatInt(0), "0");
  assert.equal(formatInt(-1234.6), "-1,235");
  assert.equal(formatInt(-0.2), "0");
  assert.equal(formatInt(NaN), "-");
});
