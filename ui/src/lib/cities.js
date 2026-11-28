// The Cities section of the recorder tab: the list the C# side sends (od_cities body) turned into display rows, and the deletion requests. Pure functions (tested under node).

/** "2026-11-01T10:00:00Z" -> a short label relative to now ("just now", "5 min ago", "3 h ago", "2 days ago", else the date). Empty / unparsable -> "never". */
export function lastPlayedLabel(iso, nowMs = Date.now()) {
  if (!iso) return "never";
  const t = Date.parse(iso);
  if (!Number.isFinite(t)) return "never";
  const s = Math.max(0, Math.round((nowMs - t) / 1000));
  if (s < 90) return "just now";
  if (s < 3600) return Math.round(s / 60) + " min ago";
  if (s < 86400) return Math.round(s / 3600) + " h ago";
  if (s < 86400 * 14) return Math.round(s / 86400) + " days ago";
  return new Date(t).toISOString().slice(0, 10);
}

/** Rows for the table: the answer's cities with the label fields filled; the list is already ordered (current first, then most recently played). */
export function cityRows(body, nowMs = Date.now()) {
  if (!body || !Array.isArray(body.cities)) return [];
  return body.cities.map((c) => ({
    key: c.key,
    name: c.name || c.key,
    current: !!c.current,
    legacy: !!c.legacy,
    days: c.days || 0,
    branches: c.branches || 0,
    bytes: c.bytes || 0,
    first_day: c.first_day,
    last_day: c.last_day,
    lastPlayed: c.current ? "now" : lastPlayedLabel(c.last_seen, nowMs),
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
  return list.map((v) => ({ value: v, label: v === 0 ? "no cap" : v >= 1000 ? v / 1000 + " GB" : v + " MB" }));
}
