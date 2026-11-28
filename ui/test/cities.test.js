// The Cities section of the recorder tab: the pure helpers, the store's requests, and the rendered list (with the confirm step wired to the right request).
import { test } from "node:test";
import assert from "node:assert/strict";
import { cityRows, deleteRequest, lastPlayedLabel, capOptions } from "../src/lib/cities.js";

const body = {
  current: "aaaa", disk_cap_mb: 500, total_bytes: 7340032,
  cities: [
    { key: "aaaa", name: "Springfield", current: true, days: 12, files: 14, branches: 2, first_day: 40, last_day: 52, bytes: 5242880, last_seen: "2026-11-01T10:00:00Z" },
    { key: "bbbb", name: "Shelbyville", current: false, days: 3, files: 3, branches: 1, first_day: 5, last_day: 7, bytes: 2097152, last_seen: "2026-10-20T10:00:00Z" },
    { key: "_legacy", name: "Before city keys (unassigned)", current: false, legacy: true, days: 1, files: 1, branches: 1, first_day: 9, last_day: 9, bytes: 1000, last_seen: null },
  ],
};

test("last played labels are relative and never throw", () => {
  const now = Date.parse("2026-11-01T12:00:00Z");
  assert.equal(lastPlayedLabel("2026-11-01T11:59:30Z", now), "just now");
  assert.equal(lastPlayedLabel("2026-11-01T11:30:00Z", now), "30 min ago");
  assert.equal(lastPlayedLabel("2026-11-01T07:00:00Z", now), "5 h ago");
  assert.equal(lastPlayedLabel("2026-10-29T12:00:00Z", now), "3 days ago");
  assert.equal(lastPlayedLabel("2026-09-01T12:00:00Z", now), "2026-09-01");
  assert.equal(lastPlayedLabel(null, now), "never");
  assert.equal(lastPlayedLabel("not a date", now), "never");
});

test("city rows keep the order of the answer, mark the current city and the legacy folder", () => {
  const rows = cityRows(body, Date.parse("2026-11-01T12:00:00Z"));
  assert.deepEqual(rows.map((r) => r.name), ["Springfield", "Shelbyville", "Before city keys (unassigned)"]);
  assert.equal(rows[0].lastPlayed, "now");
  assert.equal(rows[1].lastPlayed, "12 days ago");
  assert.equal(rows[2].lastPlayed, "never");
  assert.ok(rows[0].current && !rows[1].current && rows[2].legacy);
  assert.deepEqual(cityRows(null), []);
  assert.deepEqual(cityRows({ cities: "x" }), []);
});

test("a delete request always carries its confirmation, and the cap choices include the current value", () => {
  assert.deepEqual(deleteRequest("bbbb"), { delete_city: "bbbb", confirm: "delete_city" });
  assert.deepEqual(deleteRequest("all"), { delete_city: "all", confirm: "delete_city" });
  assert.deepEqual(capOptions(500).map((o) => o.label), ["100 MB", "250 MB", "500 MB", "1 GB", "2 GB", "5 GB", "no cap"]);
  assert.equal(capOptions(750)[0].value, 750);
  assert.equal(capOptions(0).find((o) => o.value === 0).label, "no cap");
});
