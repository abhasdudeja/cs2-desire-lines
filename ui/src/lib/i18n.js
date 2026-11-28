// Localisation core of the panel. Pure: no DOM, no React, no game (the game's `translate` function is handed in by ui/i18nHook.js).
//
// How it works (evidence and rationale: docs/LOCALISATION.md):
//  * Every user-visible text is a KEY ("Tab.table", "Filter.Origin.Title") with an en-US text in ui/locales/en-US.json. Placeholders are {UPPER_CASE}.
//  * IN THE GAME the strings live in the game's own localisation manager: the C# side (OdLocale.cs) registers every ui/locales/*.json (embedded in the DLL) with
//    LocalizationManager.AddSource(localeId, ...), under the game id gameId(key) = "CS2Od.Tab[table]" (the format the game's LocalizationValidation accepts). The panel reads them
//    with the game's `useLocalization().translate(id, fallback)` (window["cs2/l10n"]); the hook re-renders the panel when the user changes the language, and the game
//    itself falls back to en-US per key. The bundled en-US catalogue below is the fallback text passed to translate(), so the panel is always readable.
//  * IN THE BROWSER PREVIEW / TESTS there is no game: setLocale("fr-FR" | "pseudo" | ...) picks a catalogue registered with registerCatalog() (fallback en-US per key).
//  * `translate` has no interpolation and no plurals, so both are done here: {NAME} substitution, and plural variants "Key.one" / "Key.other" (+ zero/two/few/many)
//    chosen by the language's rule, which is itself a catalogue entry ("Meta.Plural"), as are the number separators ("Meta.DecimalSeparator", "Meta.GroupSeparator").
//    That keeps number and plural behaviour in step with whatever language the game really resolved, without needing Intl (the game's UI engine has no Intl).
import enUS from "../../locales/en-US.json" with { type: "json" };

export const FALLBACK_LOCALE = "en-US";
export const PSEUDO = "pseudo";
export const PLURAL_CATEGORIES = ["zero", "one", "two", "few", "many", "other"];

const catalogs = { [FALLBACK_LOCALE]: enUS };
let override = null; // a registered locale id, or PSEUDO, or null = follow the game (or en-US without a game)
let gameTranslate = null;
let numberCache = null;
const warned = new Set();

/** The id the game's localisation manager knows a key by: "Tab.table" -> "CS2Od.Tab[table]" (group.name[hash] is the only free-form id format the game accepts). */
export function gameId(key) {
  const i = key.indexOf(".");
  return i < 0 ? "CS2Od.Misc[" + key + "]" : "CS2Od." + key.slice(0, i) + "[" + key.slice(i + 1) + "]";
}

/** The reverse of gameId (used by the tests and by tools that read the game's dictionary). */
export function shortKey(id) {
  const m = /^CS2Od\.([\w$]+)\[(.+)\]$/.exec(id);
  return m ? m[1] + "." + m[2] : null;
}

export function registerCatalog(localeId, dict) {
  catalogs[localeId] = dict;
  numberCache = null;
}

export function availableLocales() {
  return Object.keys(catalogs);
}

export function getCatalog(localeId) {
  return catalogs[localeId] || null;
}

/** localeId: a registered id, "pseudo", or null/"" to follow the game. Unknown ids are ignored (returns false). */
export function setLocale(localeId) {
  if (!localeId) override = null;
  else if (localeId === PSEUDO || catalogs[localeId]) override = localeId;
  else return false;
  numberCache = null;
  return true;
}

export function getLocale() {
  return override;
}

/** Hands in the game's translate function (from useLocalization); null unbinds. Called at every render of the root, which also drops the caches. */
export function bindGameTranslate(fn) {
  gameTranslate = typeof fn === "function" ? fn : null;
  numberCache = null;
}

// ------------------------------------------------------------------------------------------------------------------------ lookup

/** Makes a string longer and visibly different without changing {PLACEHOLDERS}: [!! Ťáblé ··· !!]. Used by the preview's ?locale=pseudo to check layouts for overflow. */
export function pseudoize(text) {
  const map = { a: "á", e: "é", i: "í", o: "ö", u: "ú", A: "Á", E: "É", I: "Í", O: "Ö", U: "Ú", c: "ç", n: "ñ", y: "ý" };
  let out = "";
  let len = 0;
  for (const part of String(text).split(/(\{[A-Z][A-Z0-9_]*\})/)) {
    if (/^\{[A-Z][A-Z0-9_]*\}$/.test(part)) {
      out += part;
      len += 3;
    } else {
      for (const ch of part) {
        out += map[ch] || ch;
        len++;
      }
    }
  }
  return "[!! " + out + " " + "·".repeat(Math.max(2, Math.ceil(len * 0.35))) + " !!]";
}

function fromGame(key, fallback) {
  try {
    const v = gameTranslate(gameId(key), fallback);
    return typeof v === "string" ? v : undefined;
  } catch (e) {
    return undefined;
  }
}

/** The raw template of a key in one locale mode (forced = a locale id, PSEUDO, or undefined for the current mode); undefined when no catalogue has it. */
function lookup(key, forced) {
  const base = enUS[key];
  const loc = forced === undefined ? override : forced;
  if (loc === PSEUDO) return base === undefined ? undefined : key.startsWith("Meta.") ? base : pseudoize(base);
  if (loc) {
    const c = catalogs[loc];
    return c && c[key] !== undefined ? c[key] : base;
  }
  if (gameTranslate) {
    const v = fromGame(key, base);
    return v === undefined ? base : v;
  }
  return base;
}

function meta(name, forced) {
  const v = lookup("Meta." + name, forced);
  return v === undefined ? undefined : v;
}

// ------------------------------------------------------------------------------------------------------------------------ plurals and numbers

const PLURAL_RULES = {
  // one for exactly 1 (English, German, Dutch, Spanish, Italian, Portuguese ...)
  one_other: (n) => (n === 1 ? "one" : "other"),
  // one for 0 and 1 (French, Brazilian Portuguese)
  fr: (n) => (n >= 0 && n < 2 ? "one" : "other"),
  // no plural forms (Japanese, Korean, Chinese, Vietnamese ...)
  other: () => "other",
  // Russian, Ukrainian
  ru: (n) => {
    if (!Number.isInteger(n)) return "other";
    const m10 = n % 10;
    const m100 = n % 100;
    if (m10 === 1 && m100 !== 11) return "one";
    if (m10 >= 2 && m10 <= 4 && (m100 < 12 || m100 > 14)) return "few";
    return "many";
  },
  // Polish
  pl: (n) => {
    if (n === 1) return "one";
    if (!Number.isInteger(n)) return "other";
    const m10 = n % 10;
    const m100 = n % 100;
    if (m10 >= 2 && m10 <= 4 && (m100 < 12 || m100 > 14)) return "few";
    return "many";
  },
};

export function pluralCategory(n, rule) {
  const f = PLURAL_RULES[rule] || PLURAL_RULES.one_other;
  return f(Math.abs(Number(n)));
}

export const PLURAL_RULE_IDS = Object.keys(PLURAL_RULES);

function numberInfo() {
  if (numberCache) return numberCache;
  const decimal = meta("DecimalSeparator");
  const group = meta("GroupSeparator");
  numberCache = { decimal: decimal === undefined ? "." : decimal, group: group === undefined ? "," : group, rule: meta("Plural") || "one_other" };
  return numberCache;
}

/** 1234567 -> "1,234,567" (separator of the active language). Not finite -> "-". */
export function formatInt(n) {
  const v = Number(n);
  if (!Number.isFinite(v)) return "-";
  const { group } = numberInfo();
  const neg = v < 0 && Math.round(v) !== 0;
  const s = Math.abs(Math.round(v)).toString().replace(/\B(?=(\d{3})+(?!\d))/g, group);
  return (neg ? "-" : "") + s;
}

/** Replaces the "." of a JS-formatted decimal number text with the active language's decimal separator. */
export function localizeDecimal(text) {
  const { decimal } = numberInfo();
  return decimal === "." ? text : String(text).replace(".", decimal);
}

export function activePluralRule() {
  return numberInfo().rule;
}

function paramText(v) {
  if (typeof v === "number") return Number.isInteger(v) ? formatInt(v) : localizeDecimal(String(Math.round(v * 100) / 100));
  return String(v);
}

// ------------------------------------------------------------------------------------------------------------------------ translation

const PLACEHOLDER = /\{([A-Z][A-Z0-9_]*)\}/g;

/** The names of the {PLACEHOLDERS} of a text, in order of appearance, without duplicates. */
export function placeholders(text) {
  const out = [];
  for (const m of String(text).matchAll(PLACEHOLDER)) if (!out.includes(m[1])) out.push(m[1]);
  return out;
}

function warnMissing(key) {
  if (warned.has(key)) return;
  warned.add(key);
  if (typeof console !== "undefined") console.warn("[CS2Od] missing text key: " + key);
}

/** The template for key with the plural variant chosen by params.COUNT (when the key has variants); undefined when the key is unknown. */
function template(key, params, forced) {
  const hasVariants = enUS[key + ".other"] !== undefined;
  if (hasVariants) {
    const rule = (forced === undefined ? numberInfo() : { rule: meta("Plural", forced) || "one_other" }).rule;
    const cat = pluralCategory(params && params.COUNT !== undefined ? params.COUNT : 1, rule);
    const v = lookup(key + "." + cat, forced);
    if (v !== undefined) return v;
    return lookup(key + ".other", forced);
  }
  return lookup(key, forced);
}

/** The pieces of a translated text: strings and the raw values of the params at their placeholders (objects stay objects, for tRich). */
export function tParts(key, params, forced) {
  const tpl = template(key, params, forced);
  if (tpl === undefined) {
    warnMissing(key);
    return [key];
  }
  const out = [];
  let last = 0;
  for (const m of tpl.matchAll(PLACEHOLDER)) {
    if (m.index > last) out.push(tpl.slice(last, m.index));
    const v = params ? params[m[1]] : undefined;
    out.push(v === undefined || v === null ? "{" + m[1] + "}" : typeof v === "object" ? v : paramText(v));
    last = m.index + m[0].length;
  }
  if (last < tpl.length) out.push(tpl.slice(last));
  return out;
}

/** t("Tab.table") / t("Table.Empty.Missing", { DAYS: "3, 4" }) / t("Export.Ready", { COUNT: 120 }) (plural variants are chosen by COUNT). Numbers in params are formatted for the language. */
export function t(key, params) {
  const parts = tParts(key, params);
  return parts.length === 1 ? String(parts[0]) : parts.map((p) => (typeof p === "string" ? p : String(p))).join("");
}

/** A translator bound to one locale (used for the export files, whose texts must not follow the UI language: tFor("en-US")). */
export function tFor(localeId) {
  return (key, params) => {
    const parts = tParts(key, params, localeId);
    return parts.map((p) => (typeof p === "string" ? p : String(p))).join("");
  };
}

export function hasKey(key) {
  return enUS[key] !== undefined || enUS[key + ".other"] !== undefined;
}

/** All keys of the fallback catalogue (the source of truth). */
export function allKeys() {
  return Object.keys(enUS);
}
