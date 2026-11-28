// The Cities section of the recorder tab: the list the C# side sends (od_cities body) turned into display rows, and the deletion requests. Pure functions (tested under node).
// Every text goes through t() (keys Cities.*).
import { t } from "./i18n.js";

/** "2026-11-01T10:00:00Z" -> a short label relative to now ("just now", "5 min ago", "3 h ago", "2 days ago", else the date). Empty / unparsable -> "never". */
export function lastPlayedLabel(iso, nowMs = Date.now()) {
  if (!iso) return t("Cities.Never");
  const ms = Date.parse(iso);
  if (!Number.isFinite(ms)) return t("Cities.Never");
  const s = Math.max(0, Math.round((nowMs - ms) / 1000));
  if (s < 90) return t("Cities.Ago.JustNow");
  if (s < 3600) return t("Cities.Ago.Minutes", { N: String(Math.round(s / 60)) });
  if (s < 86400) return t("Cities.Ago.Hours", { N: String(Math.round(s / 3600)) });
  if (s < 86400 * 14) return t("Cities.Ago.Days", { COUNT: Math.round(s / 86400) });
  return new Date(ms).toISOString().slice(0, 10);
}

/** Rows for the table: the answer's cities with the label fields filled; the list is already ordered (current first, then most recently played). */
export function cityRows(body, nowMs = Date.now()) {
  if (!body || !Array.isArray(body.cities)) return [];
  return body.cities.map((c) => ({
    key: c.key,
    name: c.legacy ? t("Cities.Legacy.Name") : c.name || c.key,
    current: !!c.current,
    legacy: !!c.legacy,
    days: c.days || 0,
    branches: c.branches || 0,
    bytes: c.bytes || 0,
    first_day: c.first_day,
    last_day: c.last_day,
    lastPlayed: c.current ? t("Cities.Ago.Now") : lastPlayedLabel(c.last_seen, nowMs),
  }));
}

/** The recorder request that deletes one city's data ("all" = every city's). It only goes out after the panel's own confirm step. */
export function deleteRequest(key) {
  return { delete_city: key, confirm: "delete_city" };
}

/** Disk cap choices of the dropdown (MB, 0 = no cap); the current value is added when it is not one of them. */
export const CAP_CHOICES = [100, 250, 500, 1000, 2000, 5000, 0];

export function capOptions(current) {
  const list = CAP_CHOICES.includes(current) || current === undefined || current === null ? CAP_CHOICES : [current, ...CAP_CHOICES];
  return list.map((v) => ({ value: v, label: v === 0 ? t("Cities.Cap.None") : v >= 1000 ? t("Cities.Cap.Gb", { N: String(v / 1000) }) : t("Cities.Cap.Mb", { N: String(v) }) }));
}
