// The JSX factory merges adjacent text children into one text node (the game's UI engine lays out each text node of an element separately).
import { test } from "node:test";
import assert from "node:assert/strict";
import { createRequire } from "node:module";

const require = createRequire(import.meta.url);
globalThis.window = globalThis;
globalThis.React = require("react");
const { h } = await import("../src/ui/jsx.js");

test("adjacent strings and numbers become one text node", () => {
  const el = h("div", null, 63, "% · ", 88, " ", "arcs");
  assert.deepEqual(el.props.children, "63% · 88 arcs");
});

test("elements, null and arrays are passed through and split the text runs", () => {
  const span = h("span", null, "x");
  const el = h("div", null, "a", 1, span, "b", null, "c", "d", [span]);
  assert.deepEqual(el.props.children.map((c) => (typeof c === "object" && c !== null && !Array.isArray(c) ? "el" : c)), ["a1", "el", "b", null, "cd", [span]]);
});

test("a single child and no children are untouched", () => {
  assert.equal(h("div", null, "only").props.children, "only");
  assert.equal(h("div", null).props.children, undefined);
  const ReactDOMServer = require("react-dom/server");
  assert.equal(ReactDOMServer.renderToStaticMarkup(h("p", { className: "t" }, "n=", 3, " ", "trips")), '<p class="t">n=3 trips</p>');
});
