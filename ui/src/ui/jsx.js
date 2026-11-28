// React comes from the game: window.React is the instance the game's own UI uses (the bundles of the installed mods all do the same). JSX compiles to h().
const R = window.React;
if (!R) throw new Error("window.React is missing: the OD panel must run inside the game's UI (or the preview page, which loads React first)");

// The game's UI engine (cohtml) lays out every React text node of an element separately: "63% . 88 arcs" built from {a}% . {b} arcs came out on four lines in the first live
// check (2026-11-28). So adjacent strings and numbers in an element's children are merged into ONE text node here, for every component of the panel at once.
// Anything else (elements, null, arrays) is passed through untouched, so the positions of stateful children never change.
export function h(type, props, ...children) {
  if (children.length > 1) {
    const out = [];
    let buf = null;
    for (const c of children) {
      if (typeof c === "string" || typeof c === "number") {
        buf = buf === null ? String(c) : buf + String(c);
      } else {
        if (buf !== null) {
          out.push(buf);
          buf = null;
        }
        out.push(c);
      }
    }
    if (buf !== null) out.push(buf);
    children = out;
  }
  return R.createElement(type, props, ...children);
}
export const Fragment = R.Fragment;
export const useState = R.useState;
export const useEffect = R.useEffect;
export const useMemo = R.useMemo;
export const useRef = R.useRef;
export const useCallback = R.useCallback;
export const useSyncExternalStore = R.useSyncExternalStore;
