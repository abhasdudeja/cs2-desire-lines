// The React side of the localisation (the core is lib/i18n.js): the hook that connects the panel to the game's language, and tRich for texts that contain elements.
import { h, Fragment } from "./jsx.js";
import { tParts, bindGameTranslate } from "../lib/i18n.js";

export { t, tFor } from "../lib/i18n.js";

/**
 * Call once at the top of every ROOT component the game mounts (OdRoot, the legend card). Inside the game it calls the game's own `useLocalization()` hook
 * (window["cs2/l10n"], the module every installed mod uses for this) and hands its `translate` function to the core, so the texts come from the language the user picked and
 * the root re-renders when that language changes. Without the game (the browser preview, the tests) there is no such module and nothing happens.
 */
export function useGameLocalization() {
  const l10n = typeof window !== "undefined" ? window["cs2/l10n"] : null;
  if (l10n && typeof l10n.useLocalization === "function") {
    let translate = null;
    try {
      const loc = l10n.useLocalization();
      translate = loc && typeof loc.translate === "function" ? loc.translate : null;
    } catch (e) {
      translate = null;
    }
    bindGameTranslate(translate);
  }
}

/**
 * Like t(), for texts whose params can be React elements: tRich("Summary.Table", { PAIRS: <b>{n}</b>, TOTAL: <b>{m}</b>, UNIT: "trips" }). Returns a plain string when there is
 * no element in the params, else an array of children (adjacent strings merged: the game's UI engine lays out every text node of an element separately).
 */
export function tRich(key, params) {
  const parts = tParts(key, params);
  if (parts.every((p) => typeof p === "string")) return parts.join("");
  const out = [];
  parts.forEach((p, i) => {
    if (typeof p === "string") {
      if (typeof out[out.length - 1] === "string") out[out.length - 1] += p;
      else out.push(p);
    } else out.push(h(Fragment, { key: i }, p));
  });
  return out;
}
