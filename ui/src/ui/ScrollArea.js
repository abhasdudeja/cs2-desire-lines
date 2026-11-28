// A vertical scroll area. In the game it is the game's OWN Scrollable (window["cs2/ui"].Scrollable, the component the installed mods use for their lists): plain CSS
// `overflow-y: auto` does not take the mouse wheel in the game's UI engine, so content that was taller than its box simply could not be reached. Elsewhere (the browser
// preview, the tests) it is a div with `overflow-y: auto` (class od-scroll).
// Layout contract: the OUTER element (className) gets the size, the border and the background; the INNER element (innerClassName) gets the padding. The outer element must have a
// bounded height (a flex item with min-height: 0, or a max-height): then the content scrolls inside it when it is taller.
import { h } from "./jsx.js";

/** The game's Scrollable component when the UI library has one, else null. */
export function gameScrollable() {
  const ui = typeof window !== "undefined" ? window["cs2/ui"] : null;
  return ui && ui.Scrollable ? ui.Scrollable : null;
}

export function ScrollArea({ className, innerClassName, style, children }) {
  const Scrollable = gameScrollable();
  if (Scrollable) {
    return h(Scrollable, { vertical: true, trackVisibility: "always", className, style }, h("div", { className: innerClassName }, children));
  }
  return h("div", { className: (className ? className + " " : "") + "od-scroll", style }, h("div", { className: innerClassName }, children));
}

export default ScrollArea;
