// Every shipped language catalogue, for the places that have no game to ask: the browser previews (?locale=fr-FR) and the tests. The game build (src/index.js) does NOT import
// this file: in the game the other languages come from the game's own localisation manager (src/CS2Od/Ui/OdLocale.cs registers ui/locales/*.json with it).
import frFR from "../../locales/fr-FR.json" with { type: "json" };
import { registerCatalog, setLocale, PSEUDO } from "./i18n.js";

export const SHIPPED = { "fr-FR": frFR };

/** Registers every shipped catalogue (en-US is always there). */
export function registerAllLocales() {
  for (const [id, dict] of Object.entries(SHIPPED)) registerCatalog(id, dict);
}

/** The browser previews: registers everything and applies ?locale=<id> | pseudo. Returns the locale that is active ("" = en-US). */
export function applyLocaleParam(search) {
  registerAllLocales();
  const wanted = new URLSearchParams(search || "").get("locale");
  if (wanted && wanted !== "en-US") setLocale(wanted === "pseudo" ? PSEUDO : wanted);
  return wanted || "";
}
