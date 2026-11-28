// Lint of the panel's source for what the game's UI engine (Coherent cohtml, NOT a browser) is known or suspected to render wrongly. The panel looks fine in Chrome / Edge, so the
// browser preview proves nothing about these: this test is the guard. Rules and the evidence for each: docs/COHTML_NOTES.md. A justified exception goes into test/cohtml.allow.json
// (rule, file, optional `contains`, and a `why`); an allow entry that nothing uses any more fails the test, so the list cannot rot.
import { test } from "node:test";
import assert from "node:assert/strict";
import { readFileSync, readdirSync, statSync } from "node:fs";
import { fileURLToPath } from "node:url";
import { dirname, join, relative } from "node:path";
import { transform } from "esbuild";
import { literalsOfCode } from "./helpers/literals.js";

const here = dirname(fileURLToPath(import.meta.url));
const uiRoot = join(here, "..");
const repoRoot = join(uiRoot, "..");
const rel = (f) => relative(repoRoot, f).split("\\").join("/");

function walk(dir, exts, out = []) {
  for (const name of readdirSync(dir)) {
    if (name === "node_modules" || name === "bin" || name === "obj" || name === "dist") continue;
    const p = join(dir, name);
    if (statSync(p).isDirectory()) walk(p, exts, out);
    else if (exts.some((e) => name.endsWith(e))) out.push(p);
  }
  return out;
}

const allow = JSON.parse(readFileSync(join(here, "cohtml.allow.json"), "utf8"));
const used = new Set();
function isAllowed(rule, file, detail) {
  for (let i = 0; i < allow.length; i++) {
    const a = allow[i];
    if (a.rule === rule && a.file === file && (!a.contains || String(detail).includes(a.contains))) {
      used.add(i);
      return true;
    }
  }
  return false;
}

// ------------------------------------------------------------------------------------------------------------------------------ the rules
// Characters the game's font is known (or assumed) to have: ASCII and the accented Latin LETTERS of the French catalogue (the owner confirmed e, e, a, c with accents render).
// NOT allowed, because they were seen as empty boxes in the game: the middle dot, arrows, triangles, check mark, ellipsis sign, dashes ... and the no-break space (unknown, so avoided).
const LETTER = /[\u00C0-\u00D6\u00D8-\u00F6\u00F8-\u00FF\u0152\u0153\u0178]/;
const cp = (ch) => "U+" + ch.codePointAt(0).toString(16).toUpperCase().padStart(4, "0");

/** Characters of a text that the font may lack (comments must be removed before). Also decodes \uXXXX / \xXX escapes written in the source. */
export function badChars(text) {
  const bad = new Set();
  for (const ch of text) {
    const c = ch.codePointAt(0);
    if (c < 127 || LETTER.test(ch)) continue; // 0x7F (DEL) never appears; control characters (the \u0001 key separator) are < 32
    bad.add(cp(ch));
  }
  for (const m of text.matchAll(/\\u([0-9a-fA-F]{4})|\\u\{([0-9a-fA-F]+)\}|\\x([0-9a-fA-F]{2})/g)) {
    const c = parseInt(m[1] || m[2] || m[3], 16);
    const ch = String.fromCodePoint(c);
    if (c < 127 || LETTER.test(ch)) continue;
    bad.add(cp(ch));
  }
  return [...bad];
}

const BAD_DISPLAY = /^(inline[a-z-]*|table[a-z-]*|grid|contents|list-item|flow-root|ruby[a-z-]*|run-in|-[a-z]+-.*)$/;
const BAD_ALIGN = /^(start|end|left|right|self-start|self-end)$/;
const TABLE_TAGS = "table|thead|tbody|tfoot|tr|td|th|caption|colgroup|col";

/** Rules that look at the panel's components and style sheets. `code` is the compiled source (JSX turned into h() calls, JS comments gone). Returns [{ rule, detail }]. */
export function lintComponent(code) {
  const text = code.replace(/\/\*[\s\S]*?\*\//g, " "); // CSS comments inside the style sheets
  const out = [];
  const add = (rule, detail) => out.push({ rule, detail });
  for (const m of text.matchAll(new RegExp(`\\b(?:h|createElement)\\(\\s*["'](${TABLE_TAGS})["']`, "g"))) add("table-element", "<" + m[1] + "> element: cohtml does no table layout, use flex rows (ui/grid.js)");
  // CSS selectors on a table tag (the sheets are template literals of "selector{declarations}" rules)
  for (const css of literalsOfCode(code).templates) {
    for (const rule of css.replace(/\/\*[\s\S]*?\*\//g, " ").matchAll(/([^{};]+)\{/g)) {
      for (const tok of rule[1].split(/[\s,>+~]+/)) {
        const tag = /^[a-z0-9]*/i.exec(tok)[0].toLowerCase();
        if (tag && TABLE_TAGS.split("|").includes(tag)) add("table-element", "CSS selector on <" + tag + "> in " + JSON.stringify(rule[1].trim().slice(0, 40)));
      }
    }
  }
  for (const m of text.matchAll(/(?<![\w-])display\s*:\s*["'`]?([a-z-]+)/gi)) if (BAD_DISPLAY.test(m[1])) add("display", "display: " + m[1] + " (only flex, block and none are known to parse; log: Unable to parse declaration: display - inline-flex)");
  for (const m of text.matchAll(/(?<![\w-])(align-items|alignItems|align-self|alignSelf|align-content|alignContent|justify-content|justifyContent|justify-items|justifyItems|justify-self|justifySelf)\s*:\s*["'`]?([a-z-]+)/g)) {
    if (BAD_ALIGN.test(m[2])) add("flex-align", m[1] + ": " + m[2] + " (use flex-start / flex-end; log: Unable to parse declaration: align-items - start)");
  }
  if (/(?<![\w-])position\s*:\s*["'`]?(-webkit-)?sticky/.test(text)) add("sticky", "position: sticky is not supported");
  for (const m of text.matchAll(/(?<![\w-])(gap|row-gap|column-gap|grid-gap|rowGap|columnGap)\s*:/g)) add("gap", m[1] + ": (flex gap is unverified in cohtml: use margins)");
  for (const m of text.matchAll(/(?<![\w-])(float|cssFloat)\s*:\s*["'`]?(left|right)/g)) add("float", "float: " + m[2] + " (a floated dot drew on its own line above its text in the game: use a flex row)");
  for (const m of text.matchAll(/::?(before|after)\b/g)) add("pseudo-element", ":" + m[1] + " (pseudo-elements and their content glyphs are unverified in cohtml: use a real element)");
  for (const m of text.matchAll(/\bh\(\s*["'](text|tspan|textPath)["']/g)) add("svg-text", "<" + m[1] + "> (SVG text is not known to render in cohtml: use an HTML label over the SVG, ui/chartBox.js)");
  for (const m of text.matchAll(/\bh\(\s*["'](input|select|textarea)["']/g)) add("native-input", "<" + m[1] + "> (typing into the game UI also fires game hotkeys; the panel has no native inputs by design)");
  return out;
}

/** Rules that apply to every source file of the front end (compiled code, comments gone). */
export function lintAnyCode(code) {
  const out = [];
  for (const m of code.matchAll(/\bIntl\b/g)) out.push({ rule: "intl", detail: "Intl (not known to exist in the game's JS engine: lib/i18n.js does the number formatting)" });
  for (const m of code.matchAll(/\.toLocale(String|DateString|TimeString)\b/g)) out.push({ rule: "intl", detail: "toLocale" + m[1] + " (depends on Intl: use lib/i18n.js)" });
  const bad = badChars(code);
  if (bad.length) out.push({ rule: "non-ascii", detail: bad.join(" ") });
  return out;
}

// strips the comments of a C# file (good enough for a character check: a // inside a string would only hide text, never create a false alarm)
function stripCs(src) {
  return src.replace(/\/\*[\s\S]*?\*\//g, " ").replace(/\/\/[^\n]*/g, "");
}

async function compile(file) {
  const src = readFileSync(file, "utf8");
  const r = await transform(src, { loader: "jsx", jsx: "transform", jsxFactory: "h", jsxFragment: "Fragment", charset: "utf8", target: "es2020" });
  return r.code;
}

const jsFiles = () => walk(join(uiRoot, "src"), [".js"]);
const componentFiles = () => walk(join(uiRoot, "src", "ui"), [".js"]);

// ------------------------------------------------------------------------------------------------------------------------------ the linter itself
test("the lint finds what it is meant to find (and leaves the allowed things alone)", () => {
  const rules = (code) => lintComponent(code).map((v) => v.rule).sort();
  assert.deepEqual(rules('h("table", null, h("tr", null, h("td", null, "x")))'), ["table-element", "table-element", "table-element"]);
  assert.deepEqual(rules("const CSS = `.od-tbl td{padding:1rem}`;"), ["table-element"]);
  assert.deepEqual(rules("const CSS = `.od-gc{display:block}.od-gr{display:flex}.x{display:none}`; const s = { display: \"flex\" };"), []);
  assert.deepEqual(rules("const CSS = `.a{display:inline-block}.b{display:inline-flex}.c{display:table-cell}.d{display:grid}`;"), ["display", "display", "display", "display"]);
  assert.deepEqual(rules('h("div", { style: { display: "inline" } })'), ["display"]);
  assert.deepEqual(rules("const CSS = `.a{align-items:start}.b{justify-content:end}.c{align-self:left}.d{align-items:flex-start;justify-content:flex-end;align-items:center}`;"), ["flex-align", "flex-align", "flex-align"]);
  assert.deepEqual(rules('h("div", { style: { alignItems: "end" } })'), ["flex-align"]);
  assert.deepEqual(rules("const CSS = `.a{position:sticky;top:0}.b{gap:4rem}.c{float:left}`;"), ["float", "gap", "sticky"]);
  assert.deepEqual(rules("const CSS = `.a::before{content:'x'}.b:after{content:''}`;"), ["pseudo-element", "pseudo-element"]);
  assert.deepEqual(rules('h("svg", null, h("text", null, "x"))'), ["svg-text"]);
  assert.deepEqual(rules('h("input", null)'), ["native-input"]);
  assert.deepEqual(rules("/* td{display:inline} */ const x = 1;"), [], "CSS comments are ignored");
  assert.deepEqual(lintAnyCode("const f = new Intl.NumberFormat(); n.toLocaleString();").map((v) => v.rule), ["intl", "intl"]);
  assert.deepEqual(badChars("Pi\u00e8ce \u00e9t\u00e9 caf\u00e9 \u00c7a \u0153uvre"), [], "the French letters are fine");
  assert.deepEqual(badChars("a \u00b7 b \u25bc \u2713 \u2026 \u2014 \u2192 \u00a0 \u21c5 \u2715").sort(), ["U+00A0", "U+00B7", "U+2014", "U+2026", "U+21C5", "U+2192", "U+25BC", "U+2713", "U+2715"].sort(), "symbols, dashes and the no-break space are not");
  assert.deepEqual(badChars("a\\u0001b"), [], "the control character used as a key separator is fine");
  assert.deepEqual(badChars("x\\u00b7y"), ["U+00B7"], "an escape is decoded");
});

// ------------------------------------------------------------------------------------------------------------------------------ the source
test("components and style sheets: no table elements, no inline / table / grid display, flex-start / flex-end only, no sticky, gap, float, pseudo-elements, SVG text, native inputs", async () => {
  const offenders = [];
  for (const file of componentFiles()) {
    const code = await compile(file);
    for (const v of lintComponent(code)) if (!isAllowed(v.rule, rel(file), v.detail)) offenders.push(rel(file) + " [" + v.rule + "] " + v.detail);
  }
  assert.deepEqual(offenders, [], "see docs/COHTML_NOTES.md; a justified exception goes into ui/test/cohtml.allow.json");
});

test("every JS file of the front end: no Intl / toLocale*, and no character the game's font may lack", async () => {
  const offenders = [];
  for (const file of jsFiles()) {
    const code = await compile(file);
    for (const v of lintAnyCode(code)) if (!isAllowed(v.rule, rel(file), v.detail)) offenders.push(rel(file) + " [" + v.rule + "] " + v.detail);
  }
  assert.deepEqual(offenders, [], "symbols must be drawn with CSS shapes or written in ASCII (docs/COHTML_NOTES.md)");
});

test("the language files: only ASCII and the accented Latin letters", () => {
  const offenders = [];
  for (const file of walk(join(uiRoot, "locales"), [".json"])) {
    const json = JSON.parse(readFileSync(file, "utf8"));
    for (const [k, v] of Object.entries(json)) {
      const bad = badChars(k + " " + String(v));
      if (bad.length && !isAllowed("non-ascii", rel(file), k)) offenders.push(rel(file) + " " + k + ": " + bad.join(" "));
    }
  }
  assert.deepEqual(offenders, [], "a symbol in a text shows as an empty box in the game (use a hyphen, a comma, or a drawn shape)");
});

test("C# strings that reach the panel: only ASCII and the accented Latin letters", () => {
  const offenders = [];
  for (const file of walk(join(repoRoot, "src", "CS2Od"), [".cs"])) {
    const bad = badChars(stripCs(readFileSync(file, "utf8")));
    if (bad.length && !isAllowed("non-ascii", rel(file), bad.join(" "))) offenders.push(rel(file) + ": " + bad.join(" "));
  }
  assert.deepEqual(offenders, []);
});

test("every allow-list entry has a reason and is still needed", () => {
  for (const a of allow) assert.ok(a.rule && a.file && a.why && a.why.length > 20, "entry needs rule, file and a real `why`: " + JSON.stringify(a));
  const stale = allow.filter((_, i) => !used.has(i)).map((a) => a.rule + " " + a.file);
  assert.deepEqual(stale, [], "remove allow-list entries that nothing triggers any more");
});
