// The React side of the localisation (the core is lib/i18n.js): the hook that connects the panel to the game's language, and tRich for texts that contain elements.
import { h, Fragment, SP_EM } from "./jsx.js";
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
 * no element in the params. Otherwise it returns ONE flex row (class od-rich) whose items are the elements and the text pieces between them: the game's UI engine drops the space
 * at the start of a text that follows an element ("388pairs"), and every text node is laid out on its own, so a leading / trailing space of a piece becomes a margin of its item
 * (margins on flex items are reliable). A text piece that is longer than the row wraps inside its own item.
 */
export function tRich(key, params) {
  const raw = tParts(key, params);
  if (raw.every((p) => typeof p === "string")) return raw.join("");
  const parts = []; // adjacent strings merged: one text piece between two elements
  for (const p of raw) {
    if (typeof p === "string" && typeof parts[parts.length - 1] === "string") parts[parts.length - 1] += p;
    else parts.push(p);
  }
  const items = [];
  parts.forEach((p, i) => {
    if (typeof p !== "string") {
      items.push(h(Fragment, { key: i }, p));
      return;
    }
    if (p === "") return;
    const lead = /^\s/.test(p);
    const trail = /\s$/.test(p);
    const text = p.trim();
    const style = {};
    if (lead && items.length) style.marginLeft = SP_EM;
    if (trail && i < parts.length - 1) style.marginRight = SP_EM;
    items.push(h("span", { key: i, className: "od-rt", style }, text === "" ? undefined : text));
  });
  return h("span", { className: "od-rich" }, items);
}
