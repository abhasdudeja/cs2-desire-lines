// ScrollArea: the game's own Scrollable inside the game, a plain overflow div elsewhere; the panel's four scroll regions use it.
import { test, before, beforeEach } from "node:test";
import assert from "node:assert/strict";
import { mkdtempSync, readFileSync } from "node:fs";
import { fileURLToPath, pathToFileURL } from "node:url";
import { dirname, join } from "node:path";
import { tmpdir } from "node:os";
import { createRequire } from "node:module";
import { build } from "esbuild";

const here = dirname(fileURLToPath(import.meta.url));
const require = createRequire(import.meta.url);
let React, ReactDOMServer, mod;

before(async () => {
  React = require("react");
  ReactDOMServer = require("react-dom/server");
  globalThis.window = globalThis;
  globalThis.React = React;
  const dir = mkdtempSync(join(tmpdir(), "od_scroll_test_"));
  const out = join(dir, "scroll.mjs");
  await build({ entryPoints: [join(here, "../src/ui/ScrollArea.js")], outfile: out, bundle: true, format: "esm", platform: "node", jsx: "transform", jsxFactory: "h", jsxFragment: "Fragment", loader: { ".js": "jsx" }, logLevel: "silent", external: ["react"] });
  mod = await import(pathToFileURL(out).href);
});

beforeEach(() => {
  delete globalThis["cs2/ui"];
});

test("without the game's UI library it is a div with overflow, the padding on the inner element", () => {
  const html = ReactDOMServer.renderToStaticMarkup(React.createElement(mod.ScrollArea, { className: "od-side", innerClassName: "od-side-in" }, "content"));
  assert.equal(html, '<div class="od-side od-scroll"><div class="od-side-in">content</div></div>');
});

test("inside the game it is the game's Scrollable, vertical, with the track always visible", () => {
  let seen = null;
  globalThis["cs2/ui"] = { Scrollable: (props) => { seen = props; return React.createElement("div", { "data-scrollable": "1", className: props.className }, props.children); } };
  const html = ReactDOMServer.renderToStaticMarkup(React.createElement(mod.ScrollArea, { className: "od-content", innerClassName: "od-content-in" }, "body"));
  assert.ok(html.includes('data-scrollable="1"') && html.includes('class="od-content"') && html.includes('<div class="od-content-in">body</div>'), html);
  assert.equal(seen.vertical, true);
  assert.equal(seen.trackVisibility, "always");
  assert.ok(!html.includes("od-scroll"), "the fallback class is not used inside the game");
});

test("the filter column, the content area and both dropdown lists are scroll areas", () => {
  const read = (f) => readFileSync(join(here, "../src/ui", f), "utf8");
  assert.ok(read("FilterPanel.js").includes('<ScrollArea className="od-side" innerClassName="od-side-in">'));
  assert.ok(read("App.js").includes('<ScrollArea className="od-content" innerClassName="od-content-in">'));
  const w = read("widgets.js");
  assert.equal(w.split('<ScrollArea className={"od-dd-l"').length - 1, 2, "single and multi dropdown");
  const css = read("styles.js");
  assert.ok(!/\.od-(side|content|dd-l)\{[^}]*overflow-y:auto/.test(css), "plain CSS overflow no longer carries the scrolling of these boxes");
  assert.ok(/\.od-main\{[^}]*min-height:0/.test(css), "the main column can shrink, so the content area scrolls");
});
