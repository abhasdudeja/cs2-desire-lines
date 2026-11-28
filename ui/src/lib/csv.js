// CSV / JSON export text of the panel's views. Pure.

/** One CSV cell: quoted when it holds a comma, quote, CR or LF; a text that a spreadsheet would run as a formula gets a leading apostrophe. */
export function csvCell(v) {
  if (v === null || v === undefined) return "";
  if (typeof v === "number") return Number.isFinite(v) ? String(v) : "";
  if (typeof v === "boolean") return v ? "true" : "false";
  let s = String(v);
  if (/^[=+\-@\t\r]/.test(s) && !/^-?\d+(\.\d+)?$/.test(s)) s = "'" + s;
  return /[",\r\n]/.test(s) ? '"' + s.replace(/"/g, '""') + '"' : s;
}

/** columns: [{ key | get, title }]; rows: array of objects. Lines end with CRLF (RFC 4180) and the text starts with a BOM-less header. */
export function toCsv(columns, rows) {
  const head = columns.map((c) => csvCell(c.title)).join(",");
  const lines = [head];
  for (const r of rows) {
    lines.push(columns.map((c) => csvCell(typeof c.get === "function" ? c.get(r) : r[c.key])).join(","));
  }
  return lines.join("\r\n") + "\r\n";
}

/** Parses the CSV this module writes (used by the tests and by nothing at runtime). */
export function parseCsv(text) {
  const rows = [];
  let row = [];
  let cell = "";
  let q = false;
  for (let i = 0; i < text.length; i++) {
    const c = text[i];
    if (q) {
      if (c === '"') {
        if (text[i + 1] === '"') { cell += '"'; i++; } else q = false;
      } else cell += c;
    } else if (c === '"') q = true;
    else if (c === ",") { row.push(cell); cell = ""; }
    else if (c === "\r") { /* swallowed, the LF ends the row */ }
    else if (c === "\n") { row.push(cell); rows.push(row); row = []; cell = ""; }
    else cell += c;
  }
  if (cell.length || row.length) { row.push(cell); rows.push(row); }
  return rows;
}

/** File name stem for an export: od_<view>_<day>_<slice>; the C# side sanitises it again and appends a timestamp. */
export function exportStem(view, dayText, sliceText) {
  const parts = ["od", view, String(dayText).replace(/[^A-Za-z0-9-]+/g, "_")];
  if (sliceText && sliceText !== "all day") parts.push("t" + String(sliceText).replace(/[^0-9-]+/g, ""));
  return parts.join("_");
}

/** The JSON export: the view's name and filter, the source and the raw reply body the view was drawn from. */
export function toJsonExport(view, filterDescription, source, queryUsed, body) {
  return JSON.stringify({ view, filter: filterDescription, query: queryUsed, source, body }, null, 1);
}
